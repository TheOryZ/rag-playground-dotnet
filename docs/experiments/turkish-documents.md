# Experiment: do Turkish documents help Turkish questions?

Run: 2026-12-16 13:21. bge-m3 for retrieval, llama3.2:3b for answers (temperature 0), TopK 4, MinScore 0.45. The same 8 Turkish golden questions, each answered 3 times. EN = 22 English documents. TR = the 8 documents that hold the answers translated to Turkish by Claude (data/kestrel-haul-tr, not reviewed by a native speaker); the other 14 documents stay English as distractors.

| Corpus | expected document rank 1 (of 8) | answers CORRECT | REFUSED | WRONG | (of 24 answers) |
|---|---|---|---|---|---|
| EN | 7 | 12 | 12 | 0 | |
| TR | 7 | 18 | 6 | 0 | |

## Per question

- **customs [EN]** rank 1, top score 0.668: CORRECT: 24 saat | CORRECT: 24 saat | CORRECT: 24 saat
- **customs [TR]** rank 1, top score 0.727: CORRECT: 24 saat | CORRECT: 24 saat | CORRECT: 24 saat
- **forklift [EN]** rank 1, top score 0.700: CORRECT: 10 km/h | CORRECT: 10 km/h | CORRECT: 10 km/h
- **forklift [TR]** rank 1, top score 0.762: CORRECT: 10 km/sa | CORRECT: 10 km/sa | CORRECT: 10 km/sa
- **fuel [EN]** rank 1, top score 0.611: REFUSED: Bu bilgiyi belgelerde bulamadım. | REFUSED: Bu bilgiyi belgelerde bulamadım. | REFUSED: Bu bilgiyi belgelerde bulamadım.
- **fuel [TR]** rank 1, top score 0.664: CORRECT: Yakıt ek ücreti şu anda navlun bedelinin %7,5'dir. | CORRECT: Yakıt ek ücreti şu anda navlun bedelinin %7,5'dir. | CORRECT: Yakıt ek ücreti şu anda navlun bedelinin %7,5'dir.
- **insurance [EN]** rank 1, top score 0.581: CORRECT: 1 milyon euro | CORRECT: 1 milyon euro | CORRECT: 1 milyon euro
- **insurance [TR]** rank 1, top score 0.783: CORRECT: 1 milyon euro | CORRECT: 1 milyon euro | CORRECT: 1 milyon euro
- **leave-5y [EN]** rank 1, top score 0.674: REFUSED: Bu bilgiyi belgelerde bulamadım. | REFUSED: Bu bilgiyi belgelerde bulamadım. | REFUSED: Bu bilgiyi belgelerde bulamadım.
- **leave-5y [TR]** rank 1, top score 0.716: REFUSED: Bu bilgiyi belgelerde bulamadım. | REFUSED: Bu bilgiyi belgelerde bulamadım. | REFUSED: Bu bilgiyi belgelerde bulamadım.
- **parcel [EN]** rank 4, top score 0.551: REFUSED: Bu bilgiyi belgelerde bulamadım. | REFUSED: Bu bilgiyi belgelerde bulamadım. | REFUSED: Bu bilgiyi belgelerde bulamadım.
- **parcel [TR]** rank 3, top score 0.554: CORRECT: **31,5 kg** | CORRECT: **31,5 kg** | CORRECT: **31,5 kg**
- **rest [EN]** rank 1, top score 0.669: REFUSED: Bu bilgiyi belgelerde bulamadım. | REFUSED: Bu bilgiyi belgelerde bulamadım. | REFUSED: Bu bilgiyi belgelerde bulamadım.
- **rest [TR]** rank 1, top score 0.720: REFUSED: Bu bilgiyi belgelerde bulamadım. | REFUSED: Bu bilgiyi belgelerde bulamadım. | REFUSED: Bu bilgiyi belgelerde bulamadım.
- **tms-rto [EN]** rank 1, top score 0.625: CORRECT: TMS için kurtarma süresi hedefi (RTO) 4 saatdir. | CORRECT: TMS için kurtarma süresi hedefi (RTO) 4 saatdir. | CORRECT: TMS için kurtarma süresi hedefi (RTO) 4 saatdir.
- **tms-rto [TR]** rank 1, top score 0.782: CORRECT: TMS için kurtarma süresi hedefi (RTO) dört saattir. | CORRECT: TMS için kurtarma süresi hedefi (RTO) dört saattir. | CORRECT: TMS için kurtarma süresi hedefi (RTO) dört saattir.
