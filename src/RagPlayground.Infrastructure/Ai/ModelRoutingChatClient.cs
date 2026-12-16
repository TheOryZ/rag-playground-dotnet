using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using RagPlayground.Core.Answering;
using RagPlayground.Core.Routing;

namespace RagPlayground.Infrastructure.Ai;

/// <summary>
/// Her çağrıda <see cref="ModelRouter"/> ile yerel veya bulut modeli seçen sohbet istemcisi (ADR-0003). Uygulamanın geri kalanı
/// bunu sıradan bir <see cref="IChatClient"/> olarak görür. Bağlam (soru, getirilen parçalar) <see cref="ChatRoutingContext"/>
/// ile gelir; yoksa soru son kullanıcı mesajından alınır ve parça bilgisi boş sayılır.
/// Karar, yanıtın <c>AdditionalProperties</c> alanında <see cref="ChatRoutingContext.DecisionKey"/> anahtarıyla döner ve
/// neden koduyla loglanır. Yönlendirme bağlamı alttaki modele iletilmez (sağlayıcı seçeneği olarak sızmasın).
/// Çalışma anı yedeği: yerel çağrı hata verirse (iptal hariç) ve içerik gizli değilse ve bulut kullanılabilirse çağrı
/// bulutta yeniden denenir (FALLBACK_HOSTED). Gizli içerikte özgün hata fırlatılır. Bulut çağrısı hata verirse (kota, ağ;
/// iptal hariç) ve yerel çalışıyorsa çağrı yerelde yeniden denenir (HOSTED_FAILED_LOCAL); iki sağlayıcı da düşerse hata fırlatılır,
/// döngü olmaz. Kural 7'nin bulut tekrarında (UNSUPPORTED_HOSTED) yerele dönülmez: yerel cevap zaten desteksiz çıktı. Her bulut çağrısı <c>onHostedCall</c> ile bildirilir (kota sayacı için). Akışta (streaming) bu yedekler yoktur.
/// <paramref name="hosted"/> null ise bulut yok sayılır: her şey yerel kalır (neden kodu QUOTA_LOCAL).
/// </summary>
public sealed class ModelRoutingChatClient : DelegatingChatClient
{
    private const string SensitiveReason = "SENSITIVE_LOCAL";

    private readonly IChatClient? _hosted;
    private readonly ModelRouter _router;
    private readonly ILogger<ModelRoutingChatClient>? _logger;
    private readonly Func<bool> _localHealthy;
    private readonly Func<bool> _hostedQuotaAvailable;
    private readonly Action? _onHostedCall;

    public ModelRoutingChatClient(IChatClient local, IChatClient? hosted, ModelRouter router, ILogger<ModelRoutingChatClient>? logger = null,
        Func<bool>? localHealthy = null, Func<bool>? hostedQuotaAvailable = null, Action? onHostedCall = null) : base(local)
    {
        _onHostedCall = onHostedCall;
        _hosted = hosted;
        _router = router;
        _logger = logger;
        _localHealthy = localHealthy ?? (() => true);
        _hostedQuotaAvailable = hostedQuotaAvailable ?? (() => true);
    }

    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        var list = messages as IList<ChatMessage> ?? messages.ToList();
        var decision = Decide(list, options);
        var forwarded = WithoutContext(options);

        try
        {
            var response = await ClientFor(decision).GetResponseAsync(MessagesFor(decision, list, options), forwarded, cancellationToken);
            return Annotate(response, decision);
        }
        catch (Exception ex) when (ShouldFallBack(ex, decision))
        {
            _logger?.LogWarning(ex, "Local model failed; retrying on hosted. Reason {ReasonCode}", "FALLBACK_HOSTED");
            var withheld = ChatRoutingContext.From(options) is { } ctx ? _router.ForHosted(ctx.Chunks).Withheld : [];
            var fallback = new RoutingDecision(ModelTarget.Hosted, "FALLBACK_HOSTED", WithheldSources: withheld);
            Log(fallback);
            _onHostedCall?.Invoke();
            return Annotate(await _hosted!.GetResponseAsync(MessagesFor(fallback, list, options), forwarded, cancellationToken), fallback);
        }
        catch (Exception ex) when (ShouldFallBackToLocal(ex, decision))
        {
            _logger?.LogWarning(ex, "Hosted model failed; retrying on local. Reason {ReasonCode}", "HOSTED_FAILED_LOCAL");
            var fallback = new RoutingDecision(ModelTarget.Local, "HOSTED_FAILED_LOCAL");
            Log(fallback);
            return Annotate(await InnerClient.GetResponseAsync(list, forwarded, cancellationToken), fallback);
        }
    }

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var list = messages as IList<ChatMessage> ?? messages.ToList();
        var decision = Decide(list, options);
        await foreach (var update in ClientFor(decision).GetStreamingResponseAsync(MessagesFor(decision, list, options), WithoutContext(options), cancellationToken))
            yield return update;
    }

    private RoutingDecision Decide(IList<ChatMessage> messages, ChatOptions? options)
    {
        var context = ChatRoutingContext.From(options)
            ?? new ChatRoutingContext(messages.LastOrDefault(m => m.Role == ChatRole.User)?.Text ?? "", []);
        var decision = _router.Decide(new RoutingRequest(
            context.Question, context.Chunks, context.IsBatch, _localHealthy(), _hosted is not null && _hostedQuotaAvailable(),
            context.PreviousAnswerUnsupported));
        Log(decision);
        if (decision.Blocked)
            throw new RoutingBlockedException(decision.ReasonCode,
                $"No model may answer this request ({decision.ReasonCode}). " +
                (decision.ReasonCode switch
                {
                    "LOCAL_UNAVAILABLE_BLOCKED" => "The documents are confidential and the local model is unavailable; start Ollama and try again.",
                    "UNSUPPORTED_BLOCKED" => "The first answer was not supported by the documents and the hosted model cannot be used for a retry.",
                    _ => "The local model is unavailable and the hosted model cannot be used."
                }));
        return decision;
    }

    /// <summary>
    /// Bulut modeline gidecek mesajlar: gizli belge çıkarıldıysa istem, yalnızca kalan parçalarla yeniden kurulur
    /// (gizli metin hiçbir biçimde dışarı çıkmaz). Yerel yolda mesajlar olduğu gibi kalır.
    /// </summary>
    private IList<ChatMessage> MessagesFor(RoutingDecision d, IList<ChatMessage> original, ChatOptions? options)
    {
        if (d.Target != ModelTarget.Hosted || d.WithheldSources.Count == 0 || ChatRoutingContext.From(options) is not { } ctx) return original;
        return PromptBuilder.Build(ctx.Question, _router.ForHosted(ctx.Chunks).Kept);
    }

    private IChatClient ClientFor(RoutingDecision d)
    {
        if (d.Target != ModelTarget.Hosted) return InnerClient;
        _onHostedCall?.Invoke();
        return _hosted!;
    }

    private bool ShouldFallBackToLocal(Exception ex, RoutingDecision d) =>
        ex is not OperationCanceledException
        && d.Target == ModelTarget.Hosted
        && d.ReasonCode is not ("FALLBACK_HOSTED" or "UNSUPPORTED_HOSTED")   // local was already tried (or is down)
        && _localHealthy();

    private bool ShouldFallBack(Exception ex, RoutingDecision d) =>
        ex is not OperationCanceledException
        && d.Target == ModelTarget.Local
        && d.ReasonCode != SensitiveReason
        && _hosted is not null
        && _hostedQuotaAvailable();

    private void Log(RoutingDecision d) =>
        _logger?.LogInformation("Model routing: {Target} ({ReasonCode})", d.Target, d.ReasonCode);

    private static ChatResponse Annotate(ChatResponse response, RoutingDecision decision)
    {
        response.AdditionalProperties ??= new AdditionalPropertiesDictionary();
        response.AdditionalProperties[ChatRoutingContext.DecisionKey] = decision;
        return response;
    }

    private static ChatOptions? WithoutContext(ChatOptions? options)
    {
        if (options?.AdditionalProperties is null || !options.AdditionalProperties.ContainsKey(ChatRoutingContext.Key)) return options;
        var copy = options.Clone();
        copy.AdditionalProperties!.Remove(ChatRoutingContext.Key);
        return copy;
    }
}
