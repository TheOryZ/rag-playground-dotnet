# Makale planı: Türkçe soru, İngilizce belge. Çok dilli embedding mi, soruyu çevirmek mi?

**Durum:** Yalnızca taslak. Ölçümler yapıldıktan sonra yazılacak. Bu dosyadaki "ölçüldü" işaretli sayılar gerçek çalıştırmalardan geliyor, gerisi yapılacak deney.
**Hedef:** Medium (tam makale), LinkedIn (kısa özet). **Tohum veri:** `tests/RagPlayground.Tests/golden-questions.json` (11 soru, her biri İngilizce ve Türkçe).

## Ana fikir
Şirket belgeleri İngilizce, kullanıcılar Türkçe soruyor. Çoğu RAG öğreticisi bunu hiç ele almıyor. Tek bir küçük veri setinde iki çözümü karşılaştırıyoruz ve hangisinin ne zaman daha mantıklı olduğunu ölçülmüş sayılarla gösteriyoruz.

## Başlangıç noktası (ölçüldü)
`nomic-embed-text` (768 boyut, ağırlıklı İngilizce) ile 3 Türkçe soruda doğru belge **ilk 5 sonuca hiç girmedi**. Skorlar 0,39-0,48 aralığındaydı, yani alakasız İngilizce sorularla (en fazla 0,453) aynı seviyede. İngilizce sorularda ise cevaplanabilir 8 sorunun hepsinde doğru belge ilk 3'teydi (en iyi skorlar 0,616-0,839). Sorun sohbet modelinde değil, aramada: Gemini gibi güçlü bir sohbet modeline gitmek bunu çözmezdi, çünkü ona yanlış belgeler verilirdi.

## Karşılaştırılacak yaklaşımlar
| Kod | Yaklaşım | Beklenen artı | Beklenen eksi |
|---|---|---|---|
| A | Olduğu gibi (nomic-embed-text, Türkçe soru) | Ek maliyet yok | Ölçüldü: çalışmıyor |
| B | Soruyu önce İngilizceye çevir (LLM), sonra nomic ile ara | Mevcut index değişmez | Her soruda ek model çağrısı (gecikme), çeviri hatası aramayı bozar |
| C | Çok dilli embedding (`bge-m3`), Türkçe soru, İngilizce belge | Çeviri adımı yok, tek geçiş | 1024 boyut: şema, yeniden yükleme, depolama artışı |
| D | `bge-m3` ile hem Türkçe hem İngilizce soru (kontrol) | İngilizcede kayıp var mı görürüz | Yalnızca kontrol deneyi |

Çeviri için hangi modeli kullandığımız sonucu etkiler: yerel `llama3.2:3b` ile hosted model (Gemini) ayrı bir alt deney olarak karşılaştırılabilir.

## Nasıl ölçeceğiz
- Aynı 8 cevaplanabilir + 3 alakasız soru, Türkçe hallerinden.
- Ölçütler: hit@1, hit@3, hit@5 (doğru belge ilk k içinde mi), doğru belge skoru ile alakasız sorulardaki en yüksek skor arasındaki boşluk (eşik seçilebilir mi?), soru başına gecikme, index boyutu.
- Her yaklaşım için eşik (`MinScore`) yeniden kalibre edilecek: skor ölçeği modele bağlı, nomic için 0,55 çalıştı, bge-m3 için aynı değer geçerli olmayabilir.
- Türkçe soru çevirilerini bir Türkçe konuşur gözden geçirmeli (şu an ben yazdım).

## Makalede mutlaka olması gerekenler
- Önce başarısızlık: "Türkçe sorular belgeyi bulamıyor" ve bunu gösteren sayılar.
- Her yaklaşımın bedeli yan yana: gecikme, depolama, karmaşıklık.
- Küçük veri seti uyarısı: 8 + 3 soru istatistiksel sonuç değil, yön gösterir.
- Yaklaşımların birbirini tamamladığı durumlar (örneğin çeviri, eski index'i yeniden yüklemeden Türkçe desteği eklemenin en ucuz yolu olabilir).
- Hangi seçimi hangi durumda yapardım ve neden.

## Ek malzeme
- Aynı dil sorunu yönlendirme kuralıyla da bağlantılı: "Türkçe soru hosted modele gitsin" kuralı tek başına işe yaramıyor (ADR-0003, bulgular bölümü).
- Yerel 3B modelin İngilizce cevaplarda bile bazı sorularda reddetmesi (yıllık izin, paket ağırlığı) ayrı bir bölüm olabilir: "arama doğru, model yetersiz" ile "arama yanlış" ayrımı.
