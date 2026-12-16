# Experiment: synonyms in Turkish questions

Run: 2026-12-16 13:33. bge-m3 (retrieval), llama3.2:3b (one answer per synonym question), TopK 4, MinScore 0.45. Corpus: the 8 Turkish documents + 14 English ones. Each question is asked with the document's own words (Plain) and with synonyms (Synonym). Rank = position of the expected document among 10 retrieved chunks (0 = not in the top 10); score = best chunk of the expected document. The synonym wording was written by Claude, so it may not be what real users say.

| | Plain | Synonym | Synonym + glossary document |
|---|---|---|---|
| expected document rank 1 (of 10) | 9 | 8 | 7 |
| expected document in top 4 (the model sees these) | 10 | 8 | 8 |
| expected score above MinScore 0.45 | 10 | 10 | 10 |
| average score of the expected document | 0.712 | 0.635 | 0.635 |
| answers correct / refused / wrong | | 5 / 5 / 0 | 5 / 5 / 0 |

The glossary (data/kestrel-haul-tr/glossary/terms.md) was written with exactly the synonyms that are tested, so its column is a best case: a real glossary will not cover every synonym users choose.

## Per question (synonym wording, without / with glossary)

- **fuel** (yakıt ek ücreti -> akaryakıt farkı): plain rank 1 / 0.664; synonym rank 1 / 0.487 -> CORRECT: %7,5; with glossary rank 2 / 0.487 -> REFUSED: Bu bilgiyi belgelerde bulamadım.
- **leave-carry** (devir -> aktarma, yıl -> sene, en fazla -> en çok): plain rank 1 / 0.767; synonym rank 1 / 0.758 -> CORRECT: 5 gün.; with glossary rank 1 / 0.758 -> CORRECT: 5 gün.
- **customs** (belge -> evrak, teslim alınmak -> elimize ulaşmak): plain rank 1 / 0.757; synonym rank 1 / 0.720 -> CORRECT: 24 saat; with glossary rank 1 / 0.720 -> CORRECT: 24 saat
- **rest** (sürücü -> şoför, dinlenme -> istirahat): plain rank 1 / 0.771; synonym rank 1 / 0.715 -> REFUSED: Bu bilgiyi belgelerde bulamadım.; with glossary rank 1 / 0.715 -> CORRECT: 11 saat
- **forklift** (hız sınırı -> sürat): plain rank 1 / 0.743; synonym rank 1 / 0.706 -> CORRECT: 10 km/sa; with glossary rank 1 / 0.706 -> CORRECT: 10 km/sa
- **insurance** (taşeron -> alt yüklenici, sigorta -> poliçe, taşıyıcı -> nakliyeci): plain rank 1 / 0.774; synonym rank 1 / 0.642 -> REFUSED: Bu bilgiyi belgelerde bulamadım.; with glossary rank 1 / 0.642 -> REFUSED: Bu bilgiyi belgelerde bulamadım.
- **tms-rto** (kurtarma süresi hedefi -> en geç geri getirilmeli (kısaltma yok)): plain rank 1 / 0.713; synonym rank 1 / 0.670 -> CORRECT: Dört saat; with glossary rank 1 / 0.670 -> CORRECT: RTO (kurtarma süresi hedefi) dört saattir.
- **parcel** (paket -> kargo kolisi, azami ağırlık -> en fazla kilo): plain rank 3 / 0.530; synonym rank 5 / 0.466 -> REFUSED: Bu bilgiyi belgelerde bulamadım.; with glossary rank 6 / 0.466 -> REFUSED: Bu bilgiyi belgelerde bulamadım.
- **pickup** (teslim noktası -> gel-al noktası, bekletmek -> saklamak): plain rank 1 / 0.652; synonym rank 5 / 0.536 -> REFUSED: Bu bilgiyi belgelerde bulamadım.; with glossary rank 5 / 0.536 -> REFUSED: Bu bilgiyi belgelerde bulamadım.
- **accident** (taşeron -> alt yüklenici, bildirmek -> haber vermek): plain rank 1 / 0.751; synonym rank 1 / 0.647 -> REFUSED: Bu bilgiyi belgelerde bulamadım.; with glossary rank 1 / 0.647 -> REFUSED: Bu bilgiyi belgelerde bulamadım.
