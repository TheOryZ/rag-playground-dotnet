namespace RagPlayground.Tests;

/// <summary>
/// Türkçe belgelerdeki (data/kestrel-haul-tr) kelimelerin eş anlamlılarıyla sorulan sorular. Her soru iki biçimde:
/// Plain = belgedeki kelimelerle, Synonym = aynı anlamı başka kelimelerle (şoför/sürücü, evrak/belge, sürat/hız...).
/// </summary>
public static class SynonymQuestions
{
    public sealed record Item(string Id, string Plain, string Synonym, string Source, string[] Facts, string Swap);

    public static readonly IReadOnlyList<Item> All =
    [
        new("fuel", "Yakıt ek ücreti yüzde kaç?", "Akaryakıt farkı yüzde kaç?",
            "customer/pricing-and-surcharges.md", ["%7,5"], "yakıt ek ücreti -> akaryakıt farkı"),
        new("leave-carry", "Kullanılmayan izin günleri bir sonraki yıla devredilebilir mi, en fazla kaç gün?",
            "Kullanılmayan izin günlerim gelecek seneye aktarılabilir mi, en çok kaç gün?",
            "hr/annual-leave-policy.md", ["5 gün"], "devir -> aktarma, yıl -> sene, en fazla -> en çok"),
        new("customs", "Gümrük belgeleri sınıra ulaşmadan en az ne kadar önce teslim alınmalıdır?",
            "Gümrük evrakları sınıra varmadan en az ne kadar önce elimize ulaşmalı?",
            "compliance/customs-clearance-guide.md", ["24 saat"], "belge -> evrak, teslim alınmak -> elimize ulaşmak"),
        new("rest", "Sürücülerin günlük dinlenme süresi en az kaç saattir?", "Şoförlerin günlük istirahat süresi en az kaç saat?",
            "hr/driver-working-hours.md", ["11 saat"], "sürücü -> şoför, dinlenme -> istirahat"),
        new("forklift", "Kapalı alanda forklift hız sınırı en fazla kaç?", "Kapalı alanda forklift sürati en çok kaç olabilir?",
            "safety/warehouse-safety-rules.md", ["10 km"], "hız sınırı -> sürat"),
        new("insurance", "Taşeron en az ne kadar taşıyıcı sorumluluk sigortası taşımalıdır?",
            "Alt yüklenici firmanın en az ne kadarlık nakliyeci sorumluluk poliçesi olmalı?",
            "compliance/subcontractor-carrier-handbook.md", ["1 milyon"], "taşeron -> alt yüklenici, sigorta -> poliçe, taşıyıcı -> nakliyeci"),
        new("tms-rto", "TMS için kurtarma süresi hedefi nedir?", "Taşıma yönetim sistemi çökerse en geç kaç saatte geri getirilmeli?",
            "operations/business-continuity-plan.md", ["dört saat", "4 saat"], "kurtarma süresi hedefi -> en geç geri getirilmeli (kısaltma yok)"),
        new("parcel", "İzin verilen azami paket ağırlığı nedir?", "Bir kargo kolisi en fazla kaç kilo olabilir?",
            "customer/customer-support-faq.md", ["31,5"], "paket -> kargo kolisi, azami ağırlık -> en fazla kilo"),
        new("pickup", "Teslim noktaları paketleri kaç gün bekletir?", "Gel-al noktasında kargo kaç gün saklanır?",
            "customer/customer-support-faq.md", ["7 gün"], "teslim noktası -> gel-al noktası, bekletmek -> saklamak"),
        new("accident", "Taşeron kazayı kontrol odasına ne kadar sürede bildirmelidir?", "Alt yüklenici kaza olursa kontrol odasına en geç ne zaman haber vermeli?",
            "compliance/subcontractor-carrier-handbook.md", ["bir saat", "1 saat"], "taşeron -> alt yüklenici, bildirmek -> haber vermek"),
    ];
}
