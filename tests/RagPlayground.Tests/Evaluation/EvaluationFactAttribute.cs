namespace RagPlayground.Tests.Evaluation;

/// <summary>Bir deney, regresyon testi değil: RAG_RUN_EVAL=1 ayarlanmadıkça atlanır (yavaştır ve ek modeller gerektirir).</summary>
public sealed class EvaluationFactAttribute : FactAttribute
{
    public EvaluationFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("RAG_RUN_EVAL") != "1")
            Skip = "Evaluation experiment. Set RAG_RUN_EVAL=1 to run it.";
    }
}
