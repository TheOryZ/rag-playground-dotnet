namespace RagPlayground.Tests.Evaluation;

/// <summary>An experiment, not a regression test: skipped unless RAG_RUN_EVAL=1 (it is slow and needs extra models).</summary>
public sealed class EvaluationFactAttribute : FactAttribute
{
    public EvaluationFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("RAG_RUN_EVAL") != "1")
            Skip = "Evaluation experiment. Set RAG_RUN_EVAL=1 to run it.";
    }
}
