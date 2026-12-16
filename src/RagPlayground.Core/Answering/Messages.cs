namespace RagPlayground.Core.Answering;

/// <summary>Uygulamanın (modelin değil) ürettiği sabit metinler; dil koduna göre ("en" veya "tr").</summary>
public sealed record Messages(string EmptyQuestion, string NotInDocuments, string EmptyAnswer, string SourcesLabel, string PageLabel)
{
    public static readonly Messages English = new(
        "Please enter a question.",
        "I could not find any information about this question in the documents.",
        "The model returned an empty answer. Please try again.",
        "Sources:",
        "p.");

    public static readonly Messages Turkish = new(
        "Lütfen bir soru yazın.",
        "Bu soruyla ilgili belgelerde bilgi bulamadım.",
        "Model boş bir yanıt döndürdü. Lütfen tekrar deneyin.",
        "Kaynaklar:",
        "s.");

    public static Messages For(string language) => language == "tr" ? Turkish : English;
}
