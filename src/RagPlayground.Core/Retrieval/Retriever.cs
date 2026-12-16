using Microsoft.Extensions.AI;

namespace RagPlayground.Core.Retrieval;

/// <summary>
/// Kaç parça getirileceği ve bir parçanın alakalı sayılması için ne kadar benzer olması gerektiği.
/// <see cref="MinScore"/> varsayılanı 0.45, sentetik veri setinde bge-m3 ile yapılan ölçümlerden seçildi
/// (docs/experiments/turkish-retrieval.md): cevaplanabilir soruların en iyi parçası en az 0.551 (Türkçe) ve
/// 0.582 (İngilizce), alakasız sorular en fazla 0.339 (Türkçe) ve 0.358 (İngilizce) aldı; 0.45 her iki tarafa yaklaşık
/// 0.09-0.10 pay bırakır. Örneklem küçüktür ve skor ölçekleri embedding modeline göre değişir (nomic-embed-text için
/// yaklaşık 0.54 gerekti): model her değiştiğinde yeniden kalibre edin.
/// </summary>
public sealed record RetrievalOptions(int TopK = 4, double MinScore = 0.45)
{
    public int TopK { get; } = TopK >= 1 ? TopK : throw new ArgumentOutOfRangeException(nameof(TopK), "TopK must be at least 1.");
    public double MinScore { get; } = MinScore is >= 0 and <= 1 ? MinScore : throw new ArgumentOutOfRangeException(nameof(MinScore), "MinScore must be between 0 and 1.");
}

/// <summary>
/// Soruyu vektöre çevirir ve en benzer saklı parçaları bulur.
/// Yükleme sırasında kullanılan embedding modelinin aynısını kullanmalıdır; farklı modellerin vektörleri karşılaştırılamaz.
/// </summary>
public sealed class Retriever(
    IChunkStore store,
    IEmbeddingGenerator<string, Embedding<float>> embedder,
    RetrievalOptions? options = null)
{
    private readonly RetrievalOptions _options = options ?? new RetrievalOptions();

    public async Task<IReadOnlyList<RetrievedChunk>> RetrieveAsync(string question, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(question)) return [];

        var embedding = await embedder.GenerateAsync(question, cancellationToken: ct);
        var found = await store.SearchAsync(embedding.Vector, _options.TopK, ct);
        return found.Where(r => r.Score >= _options.MinScore).ToList();
    }
}
