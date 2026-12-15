# Makale planı: RAG'da chunking stratejileri, tahmin etmek yerine ölçmek

**Durum:** Yalnızca taslak. Makale, aşağıdaki deneyler gerçek sayılar ürettikten sonra yazılacak.
**Hedef:** Medium (tam makale), LinkedIn (kısa özet). **Zamanlama:** Eval seti hazır olduktan sonra (Q2). Başlangıç noktası, Görev 1'deki temel chunker.

## Ana fikir
Chunking, RAG'daki en ucuza değiştirilebilen ayarlardan biri, ama yanlış yapılırsa en pahalı hatalardan biri. Çoğu kaynak hazır varsayılan değerler veriyor ("500 token, %10-20 overlap"). Bu makale, birkaç varsayılanı küçük ve bilinen bir veri setinde deniyor ve gerçekte neyin değiştiğini raporluyor.

## Taslak
1. **Sorun, tek bir örnekle:** Ortadan kesilmiş bir cümle ("receive" / "24 working days") ve hiçbir parçanın tek başına cevaplayamadığı soru.
2. **Karşılaştırılan stratejiler**
   - Sabit boyutlu karakter bölme (başlangıç noktası, naif yöntem)
   - Paragraf bazlı (bütün paragrafları sınıra kadar birleştirme)
   - Yapı bazlı (önce markdown başlıkları, sonra paragraflar): bu projedeki yöntem
   - Overlap: 0 / 100 / 160 karakter, yalnızca sınırı aşan paragrafların içinde
   - Her parçaya başlık öneki ekleme (bağlamsal chunking): açık / kapalı
3. **Nasıl ölçtüm:** Sentetik Kestrel Haul veri setinde 30-50 "altın soru". Ölçütler: hit@k (doğru parça ilk k sonuç içinde mi), üretilen parça sayısı, ortalama parça uzunluğu, ilk k içindeki tekrar eden sonuçlar.
4. **Sonuçlar:** Tek bir tablo, ardından beni şaşırtanlar (işe yaramayanlar dahil).
5. **Ben ne kullanırdım ve neden**, ayrıca bu deneyin sınırları (küçük veri seti, tek embedding modeli, token yerine karakter).
6. **Kod:** Repo bağlantısı. Chunker yaklaşık 100 satır.

## Yolda öğrendiğim hata (makaleye girecek)
İlk sürümde overlap'i yalnızca **tam cümlelerle** ve en fazla 100 karakterle sınırlamıştım. Kısa cümleli sentetik testlerim geçti. Gerçek düzyazıda ise cümleler 150-300 karakter olduğu için hiçbir cümle 100 karaktere sığmadı ve **overlap hiç oluşmadı**. Uzun belgeler eklenince bir test başarısız olarak bunu yakaladı. Çözüm: hiçbir tam cümle sığmıyorsa son cümlenin kuyruğunu kelime sınırından taşımak. Ders: Sentetik ve kısa örneklerle geçen test, gerçek veriyle geçmeyebilir.

## Bu makale için kurallar
- Yalnızca gerçekten ölçtüğüm sayıları yazarım; ödünç alınmış benchmark'ları kendi sonucummuş gibi sunmam.
- Şirket verisi yok: veri seti sentetiktir ve makalede bu açıkça belirtilir.
- En az bir başarısızlık gösteririm (en iyi strateji bile yanlış yaptığı bir soru).
