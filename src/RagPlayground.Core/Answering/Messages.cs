namespace RagPlayground.Core.Answering;

/// <summary>Fixed texts that the application (not the model) produces, per language code ("en" or "tr").</summary>
public sealed record Messages(string EmptyQuestion, string NotInDocuments, string EmptyAnswer, string SourcesLabel)
{
    public static readonly Messages English = new(
        "Please enter a question.",
        "I could not find this information in the documents.",
        "The model returned an empty answer. Please try again.",
        "Sources:");

    public static readonly Messages Turkish = new(
        "Lütfen bir soru yazın.",
        "Bu bilgiyi belgelerde bulamadım.",
        "Model boş bir yanıt döndürdü. Lütfen tekrar deneyin.",
        "Kaynaklar:");

    public static Messages For(string language) => language == "tr" ? Turkish : English;
}
