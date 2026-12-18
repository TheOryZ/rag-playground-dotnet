namespace RagPlayground.Core.Answering;

/// <summary>Sunum katmanlarının (CLI, web) soru sorduğu ön kapı. Testlerde sahtesi kullanılır.</summary>
public interface IQuestionService
{
    Task<Answer> AskAsync(string question, CancellationToken ct);
}
