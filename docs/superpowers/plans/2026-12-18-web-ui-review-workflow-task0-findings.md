# Task 0 findings: MAF Workflows 1.29.0 (verified by running tests)

Package `Microsoft.Agents.AI.Workflows` 1.29.0: nuget.org owner Microsoft (verified), licence MIT, repo github.com/microsoft/agent-framework, ~6.4M downloads, no vulnerabilities (`dotnet list package --vulnerable --include-transitive`).
Tests: `tests/RagPlayground.Tests/Workflows/WorkflowCharacterizationTests.cs` (4 tests, all pass).

## Decision: **A** (checkpoint + RequestPort persisted to files works)
`Checkpoint_PersistsToDisk_AcrossManagerInstances` passes: a run is started with a `FileSystemJsonCheckpointStore` (files appear on disk), a brand-new store and manager over the same folder finds the checkpoint again, the pending request is re-emitted, the answer finishes the workflow.

## Verified API (what later tasks use)
- Executor: `class X() : Executor<TIn, TOut>("stable-id")` with `public override ValueTask<TOut> HandleAsync(TIn, IWorkflowContext, CancellationToken)`; or `Executor<TIn>` (no return) for a terminal step.
- **An executor that calls `context.YieldOutputAsync(...)` must declare the output type**: `protected override ProtocolBuilder ConfigureProtocol(ProtocolBuilder b) => base.ConfigureProtocol(b).YieldsOutput<string>();`. Without it the run fails with `Cannot output object of type String. Expecting one of []` (seen as `ExecutorFailedEvent`).
- Builder: `new WorkflowBuilder(startExecutor)`; `AddEdge(a, b)`; **conditional branch** `AddEdge<TMessage>(a, b, Func<TMessage,bool>)`; `WithOutputFrom(executors...)`; `Build()`. Executors convert implicitly to `ExecutorBinding`.
- Human step: `RequestPort.Create<TRequest, TResponse>("id")`; wire `AddEdge(toRequest, port)` and `AddEdge(port, afterResponse)` (the next executor takes `TResponse`).
- Run: `InProcessExecution.RunStreamingAsync(workflow, input, checkpointManager?, sessionId?)` returns `StreamingRun` (`await using`). Watch with `run.WatchStreamAsync(blockOnPendingRequest: false)`: the stream **ends** at the human halt instead of blocking. Events: `WorkflowOutputEvent.Data`, `RequestInfoEvent.Request` (`ExternalRequest`: `TryGetDataAs<T>(out T)`, `CreateResponse(object)`), `SuperStepCompletedEvent.CompletionInfo.Checkpoint` (`CheckpointInfo`), `WorkflowErrorEvent`, `ExecutorFailedEvent`.
- Answer: `await run.SendResponseAsync(request.CreateResponse(new Answer(...)))` then `WatchStreamAsync(false)` again.
- Checkpoint storage: `new FileSystemJsonCheckpointStore(DirectoryInfo)` (IDisposable) + `CheckpointManager.CreateJson(store, JsonSerializerOptions)`; in memory: `CheckpointManager.CreateInMemory()`.
- Resume (also in a new process): `manager.GetLatestCheckpointAsync(sessionId)` then `InProcessExecution.ResumeStreamingAsync(newWorkflow /*same executor ids and topology*/, checkpoint, manager)`; the pending request is **re-emitted** as `RequestInfoEvent`. The **session id** is what the service must remember (use the review id).

## Not verified yet (to be covered by Task 5 tests)
- Behaviour with a corrupt or missing checkpoint file (Review Focus 1).
- Several workflows/sessions sharing one checkpoint folder.
- Records used as request/response payloads serialize with default `JsonSerializerOptions` (the tests used private nested records and passed).
