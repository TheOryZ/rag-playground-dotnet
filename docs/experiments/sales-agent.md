# Experiment: the sales agent on real Gemini

Run: 2026-12-18 13:33. gemini-3.1-flash-lite, MafQuestionAgent (document search + 3 sales tools), bge-m3, persistent database (26 documents, 1,200 synthetic orders). One run per question and language; about 82 hosted requests in total. CORRECT = grounded answer that contains every expected fact (and used the expected tools); REFUSED = the agent said it could not find it; WRONG = a grounded answer that misses a fact or skips a tool; NO_ANSWER = the agent could not run (error shown).

## Sales and mixed questions

Totals: 14 correct, 0 refused, 0 wrong, 0 no answer, of 14.

| Question | Result | Detail |
|---|---|---|
| sales-de-march [en] | CORRECT | The total sales in Germany in March 2026 were 130,762.96 EUR in 34 orders. |
| sales-de-march [tr] | CORRECT | Mart 2026'da Almanya'daki toplam satışlar 130,762.96 EUR olup, toplam 34 sipariş gerçekleşmiştir. |
| sales-top-q1 [en] | CORRECT | Our top customer in the first quarter of 2026 was Eastgate Pharma Supply, with 97,578.19 EUR in sales (18 orders). |
| sales-top-q1 [tr] | CORRECT | 2026'nın ilk çeyreğinde en çok satış yaptığımız müşteri 97,578.19 EUR (18 sipariş) ile Eastgate Pharma Supply'dır. |
| sales-best-region [en] | CORRECT | The region with the highest sales in 2026 was TR, with 1,555,783.58 EUR. |
| sales-best-region [tr] | CORRECT | 2026 yılında en yüksek satışa sahip bölge 1,555,783.58 EUR ile TR bölgesidir. |
| sales-express [en] | CORRECT | The total of Express sales from 2026-01-01 to 2026-12-18 was 1,568,094.23 EUR in 314 orders. |
| sales-express [tr] | CORRECT | 2026 yılında Express hizmetinin toplam satışı 1,568,094.23 EUR'dur (314 sipariş). |
| sales-pl-june [en] | CORRECT | There were 22 orders placed in Poland in June 2026. |
| sales-pl-june [tr] | CORRECT | Haziran 2026'da Polonya'da 22 sipariş verildi. |
| mixed-fuel-de [en] | CORRECT | The fuel surcharge is currently 7.5% of the freight charge. Total sales in Germany in March 2026 were 130,762.96 EUR across 34 orders. |
| mixed-fuel-de [tr] | CORRECT | Yakıt ek ücreti %7,5'tir. Mart 2026'da Almanya'daki toplam satışlar 130.762,96 EUR (34 sipariş) olmuştur. |
| mixed-locker-nl [en] | CORRECT | The locker collection code is valid for 48 hours after the parcel is placed in the locker. Total sales in the Netherlands in April 2026 were 157,819.23 EUR in 3... |
| mixed-locker-nl [tr] | CORRECT | Dolap teslim alma kodu, paket dolaba yerleştirildikten sonra 48 saat boyunca geçerlidir.  Nisan 2026'da Hollanda'daki toplam satışlar 157,819.23 EUR (33 sipariş... |

## Document questions through the agent (the 12 golden document questions)

Totals: 23 correct, 1 refused, 0 wrong, 0 no answer, of 24.

| Question | Result | Detail |
|---|---|---|
| leave-5y [en] | CORRECT | Employees with 3 to 7 years of service receive 24 working days of paid annual leave per calendar year. |
| leave-5y [tr] | CORRECT | 5 yıllık hizmeti olan çalışanlar yılda **24 iş günü** yıllık izin hakkına sahiptir. |
| fuel [en] | CORRECT | The fuel surcharge is currently 7.5% of the freight charge. |
| fuel [tr] | CORRECT | Yakıt ek ücreti şu anda navlun ücretinin %7,5'idir. |
| customs [en] | CORRECT | Customs documents must be received at least 24 hours before the truck reaches the border. |
| customs [tr] | CORRECT | Gümrük belgeleri, tır sınıra ulaşmadan en az **24 saat** önce teslim edilmelidir. |
| parcel [en] | CORRECT | The maximum parcel weight is 31.5 kg. Larger items are handled as part loads. |
| parcel [tr] | REFUSED | Bu soruyla ilgili belgelerde bilgi bulamadım. |
| tms-rto [en] | CORRECT | The recovery time objective for the TMS is four hours. |
| tms-rto [tr] | CORRECT | TMS için kurtarma süresi hedefi (RTO) dört saattir. |
| insurance [en] | CORRECT | Every subcontractor must carry carrier liability insurance of at least 1 million euros per claim and general liability insurance of at least 2 million euros per... |
| insurance [tr] | CORRECT | Bir taşeron, her bir talep için en az 1 milyon avro tutarında taşıyıcı sorumluluk sigortası taşımalıdır. |
| rest [en] | CORRECT | Drivers must have a daily rest of at least 11 hours, which can be reduced to 9 hours at most three times between two weekly rests. |
| rest [tr] | CORRECT | Sürücülerin günlük en az 11 saat dinlenmesi gerekmektedir. Bu süre, iki haftalık dinlenme süresi arasında en fazla üç kez 9 saate kadar düşürülebilir. |
| forklift [en] | CORRECT | The speed limit for forklifts indoors is 10 km/h. |
| forklift [tr] | CORRECT | Depo içinde forklift hız sınırı 10 km/h'dir. Yaya geçitlerinin yakınında ise bu sınır 5 km/h'ye düşmektedir. |
| cafeteria [en] | CORRECT | The depot cafeteria opens at 07:45 on weekdays. |
| cafeteria [tr] | CORRECT | Depo kafeteryası hafta içi günlerde 07:45'te açılmaktadır. |
| parking-b [en] | CORRECT | Visitors may stay in parking zone B for a maximum of 4 hours. |
| parking-b [tr] | CORRECT | B park bölgesinde bir ziyaretçi en fazla 4 saat kalabilir. |
| locker-large [en] | CORRECT | The maximum weight for a large parcel locker is 20 kg. |
| locker-large [tr] | CORRECT | Büyük paket dolabı için azami ağırlık 20 kg'dır. |
| locker-code [en] | CORRECT | The collection code is valid for 48 hours after the parcel is placed in the locker. |
| locker-code [tr] | CORRECT | Dolap teslim alma kodu, paket dolaba yerleştirildikten sonra 48 saat boyunca geçerlidir. Bu sürenin sonunda kodun geçerliliği sona erer ve paket dolaptan alınar... |

## Unrelated questions (must be refused)

| Question | Result |
|---|---|
| france [en] | refused (correct) |
| france [tr] | refused (correct) |
| worldcup [en] | refused (correct) |
| worldcup [tr] | refused (correct) |
| poem [en] | refused (correct) |
| poem [tr] | refused (correct) |

