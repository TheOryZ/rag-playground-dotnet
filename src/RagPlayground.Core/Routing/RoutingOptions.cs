namespace RagPlayground.Core.Routing;

/// <summary>
/// Yönlendirme ayarları (ADR-0003). Eşikler ilk tahminlerdir; Q2'deki değerlendirme seti ile doğrulanana kadar kesin sayılmaz.
/// <paramref name="ConfidentialCategories"/> ve <paramref name="ConfidentialSources"/> kural 1'dir: bunlardan biri
/// getirilen parçalar arasındaysa içerik asla dışarı gönderilmez.
/// <paramref name="NonEnglishToHosted"/> kural 5'i açar/kapatır: Türkçe belgelerle yerel model Türkçe sorularda daha iyi
/// çıktı (docs/experiments/turkish-documents.md), bu yüzden kural kapatılıp ölçülebilmelidir.
/// <paramref name="MultiDocumentSources"/>: bu sayıda veya daha fazla farklı belge = çok belgeli sentez.
/// <paramref name="MaxLocalContextChars"/>: bundan uzun bağlam yerel modele verilmez.
/// <paramref name="StrongMatchScore"/>: en iyi parçanın skoru bunun altındaysa eşleşme zayıf sayılır.
/// </summary>
public sealed record RoutingOptions(
    IReadOnlyList<string> ConfidentialCategories,
    IReadOnlyList<string> ConfidentialSources,
    bool NonEnglishToHosted = true,
    int MultiDocumentSources = 3,
    int MaxLocalContextChars = 6000,
    double StrongMatchScore = 0.60);
