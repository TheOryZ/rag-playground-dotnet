using System.Text.Json;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Agents.AI.Workflows.Checkpointing;

namespace RagPlayground.Tests.Workflows;

/// <summary>
/// Characterization tests (Task 0): they record how the real MAF Workflows API behaves, so the review workflow is built on
/// verified behaviour instead of documentation. They are not tests of our own code.
/// </summary>
public sealed class WorkflowCharacterizationTests : IDisposable
{
    private sealed record Question(string Text);
    private sealed record Answer(string Decision);

    private sealed class Scan() : Executor<string, string>("scan")
    {
        public override ValueTask<string> HandleAsync(string message, IWorkflowContext context, CancellationToken cancellationToken = default)
            => ValueTask.FromResult(message);
    }

    private sealed class Clean() : Executor<string>("clean")
    {
        protected override ProtocolBuilder ConfigureProtocol(ProtocolBuilder protocolBuilder) => base.ConfigureProtocol(protocolBuilder).YieldsOutput<string>();
        public override async ValueTask HandleAsync(string message, IWorkflowContext context, CancellationToken cancellationToken = default)
            => await context.YieldOutputAsync("clean:" + message, cancellationToken);
    }

    private sealed class ToQuestion() : Executor<string, Question>("toQuestion")
    {
        public override ValueTask<Question> HandleAsync(string message, IWorkflowContext context, CancellationToken cancellationToken = default)
            => ValueTask.FromResult(new Question(message));
    }

    private sealed class AfterAnswer() : Executor<Answer>("afterAnswer")
    {
        protected override ProtocolBuilder ConfigureProtocol(ProtocolBuilder protocolBuilder) => base.ConfigureProtocol(protocolBuilder).YieldsOutput<string>();
        public override async ValueTask HandleAsync(Answer message, IWorkflowContext context, CancellationToken cancellationToken = default)
            => await context.YieldOutputAsync("answer:" + message.Decision, cancellationToken);
    }

    private static Workflow Build()
    {
        var scan = new Scan();
        var clean = new Clean();
        var toQuestion = new ToQuestion();
        var port = RequestPort.Create<Question, Answer>("review");
        var afterAnswer = new AfterAnswer();

        var builder = new WorkflowBuilder(scan);
        builder.AddEdge<string>(scan, clean, text => !text.Contains("SSN"));
        builder.AddEdge<string>(scan, toQuestion, text => text.Contains("SSN"));
        builder.AddEdge(toQuestion, port);
        builder.AddEdge(port, afterAnswer);
        builder.WithOutputFrom(clean, afterAnswer);
        return builder.Build();
    }

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "rag-wf-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { /* best effort */ } }

    /// <summary>Watches until the workflow ends or halts waiting for a human. Returns what was seen.</summary>
    private static async Task<(List<string> Outputs, List<RequestInfoEvent> Requests, CheckpointInfo? LastCheckpoint)> WatchAsync(StreamingRun run)
    {
        var outputs = new List<string>();
        var requests = new List<RequestInfoEvent>();
        CheckpointInfo? last = null;
        await foreach (var evt in run.WatchStreamAsync(blockOnPendingRequest: false))
        {
            switch (evt)
            {
                case WorkflowOutputEvent output: outputs.Add((string)output.Data!); break;
                case RequestInfoEvent request: requests.Add(request); break;
                case SuperStepCompletedEvent step when step.CompletionInfo?.Checkpoint is { } checkpoint: last = checkpoint; break;
                case WorkflowErrorEvent error: throw new InvalidOperationException("Workflow error: " + error.Data);
                case ExecutorFailedEvent failed: throw new InvalidOperationException("Executor failed: " + failed.Data);
            }
        }
        return (outputs, requests, last);
    }

    [Fact]
    public async Task Branching_RoutesByCondition()
    {
        await using (var cleanRun = await InProcessExecution.RunStreamingAsync(Build(), "plain policy text"))
        {
            var (outputs, requests, _) = await WatchAsync(cleanRun);
            Assert.Equal(["clean:plain policy text"], outputs);
            Assert.Empty(requests);
        }

        await using var sensitiveRun = await InProcessExecution.RunStreamingAsync(Build(), "employee SSN list");
        var (sensitiveOutputs, sensitiveRequests, _) = await WatchAsync(sensitiveRun);
        Assert.Empty(sensitiveOutputs);
        var request = Assert.Single(sensitiveRequests);
        Assert.True(request.Request.TryGetDataAs<Question>(out var question));
        Assert.Equal("employee SSN list", question!.Text);
    }

    [Fact]
    public async Task RequestPort_PausesAndResumesInSameRun()
    {
        await using var run = await InProcessExecution.RunStreamingAsync(Build(), "employee SSN list");
        var (_, requests, _) = await WatchAsync(run);
        var request = Assert.Single(requests).Request;

        await run.SendResponseAsync(request.CreateResponse(new Answer("confidential")));
        var (outputs, _, _) = await WatchAsync(run);

        Assert.Equal(["answer:confidential"], outputs);
    }

    [Fact]
    public async Task Checkpoint_InMemory_ResumesInNewRunWithPendingRequest()
    {
        var manager = CheckpointManager.CreateInMemory();
        CheckpointInfo? checkpoint;
        await using (var first = await InProcessExecution.RunStreamingAsync(Build(), "employee SSN list", manager))
        {
            (_, _, checkpoint) = await WatchAsync(first);
        }
        Assert.NotNull(checkpoint);

        await using var resumed = await InProcessExecution.ResumeStreamingAsync(Build(), checkpoint!, manager);
        var (_, reEmitted, _) = await WatchAsync(resumed);
        var request = Assert.Single(reEmitted).Request;
        Assert.True(request.TryGetDataAs<Question>(out var question));
        Assert.Equal("employee SSN list", question!.Text);

        await resumed.SendResponseAsync(request.CreateResponse(new Answer("asIs")));
        var (outputs, _, _) = await WatchAsync(resumed);
        Assert.Equal(["answer:asIs"], outputs);
    }

    [Fact]
    public async Task Checkpoint_PersistsToDisk_AcrossManagerInstances()
    {
        var sessionId = Guid.NewGuid().ToString("N");
        var directory = Directory.CreateDirectory(_dir);

        using (var store = new FileSystemJsonCheckpointStore(directory))
        {
            var manager = CheckpointManager.CreateJson(store, new JsonSerializerOptions());
            await using var first = await InProcessExecution.RunStreamingAsync(Build(), "employee SSN list", manager, sessionId);
            var (_, requests, _) = await WatchAsync(first);
            Assert.Single(requests);
        }
        Assert.NotEmpty(Directory.EnumerateFiles(_dir, "*", SearchOption.AllDirectories));

        // A "restarted server": brand-new store and manager over the same folder. Only the session id is remembered.
        using var store2 = new FileSystemJsonCheckpointStore(directory);
        var manager2 = CheckpointManager.CreateJson(store2, new JsonSerializerOptions());
        var latest = await manager2.GetLatestCheckpointAsync(sessionId);
        Assert.NotNull(latest);

        await using var resumed = await InProcessExecution.ResumeStreamingAsync(Build(), latest!, manager2);
        var (_, reEmitted, _) = await WatchAsync(resumed);
        var request = Assert.Single(reEmitted).Request;
        Assert.True(request.TryGetDataAs<Question>(out var question));
        Assert.Equal("employee SSN list", question!.Text);

        await resumed.SendResponseAsync(request.CreateResponse(new Answer("confidential")));
        var (outputs, _, _) = await WatchAsync(resumed);
        Assert.Equal(["answer:confidential"], outputs);
    }
}
