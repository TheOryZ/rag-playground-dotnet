# Experiment: retrieving English documents for Turkish questions

Run: 2026-12-16 08:24. Dataset: 22 synthetic English documents, 81 chunks. Questions: 8 answerable + 3 unrelated (`tests/RagPlayground.Tests/golden-questions.json`; Turkish versions written by Claude, not yet reviewed by a native speaker).
Models: nomic-embed-text (768 dims), bge-m3 (1024 dims), translation with llama3.2:3b. Search: exact cosine, top 5, no score threshold. Ingestion time incl. model load: nomic 2.8s, bge-m3 5.7s.

## Summary

| Approach | hit@1 | hit@3 | hit@5 | lowest top-1 score (answerable) | highest top-1 score (unrelated) | gap | at midpoint threshold: kept / rejected | avg ms per question |
|---|---|---|---|---|---|---|---|---|
| A0 nomic, English question | 7/8 | 8/8 | 8/8 | 0.616 | 0.453 | +0.163 | 0.535: 8/8 / 3/3 | 15 |
| A nomic, Turkish question | 2/8 | 2/8 | 3/8 | 0.456 | 0.484 | -0.028 | no separating threshold | 15 |
| B nomic, Turkish translated to English | 7/8 | 7/8 | 7/8 | 0.609 | 0.503 | +0.107 | 0.556: 8/8 / 3/3 | 303 |
| C bge-m3, Turkish question | 7/8 | 7/8 | 8/8 | 0.551 | 0.339 | +0.212 | 0.445: 8/8 / 3/3 | 22 |
| D bge-m3, English question | 8/8 | 8/8 | 8/8 | 0.582 | 0.358 | +0.224 | 0.470: 8/8 / 3/3 | 20 |

hit@k: the expected document is among the first k chunks. A positive gap means a single score threshold can separate answerable from unrelated questions.

## Per question (rank of the expected document, 0 = not in top 5; top-1 score)

### A0 nomic, English question

| Question | rank | top-1 score | top-1 document | ms |
|---|---|---|---|---|
| leave-5y | 1 | 0.765 | hr/annual-leave-policy.md | 15 |
| fuel | 1 | 0.663 | customer/pricing-and-surcharges.md | 14 |
| customs | 1 | 0.839 | compliance/customs-clearance-guide.md | 14 |
| parcel | 2 | 0.616 | customer/pricing-and-surcharges.md | 15 |
| tms-rto | 1 | 0.794 | operations/business-continuity-plan.md | 15 |
| insurance | 1 | 0.742 | compliance/subcontractor-carrier-handbook.md | 14 |
| rest | 1 | 0.798 | hr/driver-working-hours.md | 14 |
| forklift | 1 | 0.754 | safety/warehouse-safety-rules.md | 15 |
| france (unrelated) | - | 0.453 | hr/expense-reimbursement.md | 14 |
| worldcup (unrelated) | - | 0.436 | compliance/data-protection-policy.md | 14 |
| poem (unrelated) | - | 0.444 | operations/fleet-maintenance-schedule.md | 15 |

### A nomic, Turkish question

| Question | rank | top-1 score | top-1 document | ms |
|---|---|---|---|---|
| leave-5y | 0 | 0.458 | compliance/dangerous-goods-policy.md | 16 |
| fuel | 0 | 0.456 | safety/vehicle-accident-procedure.md | 15 |
| customs | 0 | 0.473 | compliance/dangerous-goods-policy.md | 16 |
| parcel | 0 | 0.480 | compliance/dangerous-goods-policy.md | 16 |
| tms-rto | 1 | 0.543 | operations/business-continuity-plan.md | 16 |
| insurance | 4 | 0.483 | hr/driver-working-hours.md | 16 |
| rest | 0 | 0.492 | compliance/dangerous-goods-policy.md | 15 |
| forklift | 1 | 0.602 | safety/warehouse-safety-rules.md | 16 |
| france (unrelated) | - | 0.484 | compliance/customs-clearance-guide.md | 15 |
| worldcup (unrelated) | - | 0.473 | operations/service-levels.md | 16 |
| poem (unrelated) | - | 0.443 | compliance/data-protection-policy.md | 14 |

### B nomic, Turkish translated to English

| Question | rank | top-1 score | top-1 document | ms | translation |
|---|---|---|---|---|---|
| leave-5y | 1 | 0.779 | hr/annual-leave-policy.md | 193 | After 5 years of service, there are 13 days of annual leave. |
| fuel | 1 | 0.660 | customer/pricing-and-surcharges.md | 119 | The fuel surcharge is 10%. |
| customs | 1 | 0.775 | compliance/customs-clearance-guide.md | 219 | Customs documents must be delivered at the border crossing with the truck before it crosses the border. |
| parcel | 0 | 0.609 | compliance/dangerous-goods-policy.md | 125 | The maximum weight allowed for a package. |
| tms-rto | 1 | 0.803 | operations/business-continuity-plan.md | 502 | The Mean Time To Repair (MTTR) for TMS is not specified, however, the Recovery Time Objective (RTO) is the maximum amount of time that a system or application can be unavailable before it is considered to be in a critical state. |
| insurance | 1 | 0.749 | compliance/subcontractor-carrier-handbook.md | 196 | A person who is an intermediary must have at least liability insurance for transporters. |
| rest | 1 | 0.817 | hr/driver-working-hours.md | 180 | A driver should rest for at least 7-8 hours every day. |
| forklift | 1 | 0.809 | safety/warehouse-safety-rules.md | 160 | The forklift speed limit inside the warehouse is not specified. |
| france (unrelated) | - | 0.444 | hr/expense-reimbursement.md | 56 | Paris |
| worldcup (unrelated) | - | 0.503 | compliance/customs-clearance-guide.md | 99 | France kazandı. |
| poem (unrelated) | - | 0.470 | compliance/dangerous-goods-policy.md | 1487 | Deniz, sonsuz ve gizli, bir world'de bir world'den ayrılır. Suların sakinliği, ruhunu sarmakta ve kalmakta. Deniz, bir yüzyılın geçmesi, bir anın geçmesi gibi. Suların derinliği, bir secrets tutmaktadır. Deniz, bir sefere binen bir insanı, bir world'den diğer world'a taşıyabilir. Suların yüzeyi, bir hikaye anlatır. Deniz, bir umutsuzluğun, bir umudun source'sudur. Suların sesi, bir sesin sesidir. Deniz, bir world'den diğer world'a, bir yolculukta, bir sefere binir. |

### C bge-m3, Turkish question

| Question | rank | top-1 score | top-1 document | ms |
|---|---|---|---|---|
| leave-5y | 1 | 0.674 | hr/annual-leave-policy.md | 26 |
| fuel | 1 | 0.611 | customer/pricing-and-surcharges.md | 21 |
| customs | 1 | 0.668 | compliance/customs-clearance-guide.md | 20 |
| parcel | 4 | 0.551 | customer/claims-and-damage-policy.md | 22 |
| tms-rto | 1 | 0.625 | operations/business-continuity-plan.md | 23 |
| insurance | 1 | 0.581 | compliance/subcontractor-carrier-handbook.md | 20 |
| rest | 1 | 0.669 | hr/driver-working-hours.md | 22 |
| forklift | 1 | 0.700 | safety/warehouse-safety-rules.md | 23 |
| france (unrelated) | - | 0.332 | hr/expense-reimbursement.md | 22 |
| worldcup (unrelated) | - | 0.313 | compliance/data-protection-policy.md | 19 |
| poem (unrelated) | - | 0.339 | operations/fleet-maintenance-schedule.md | 29 |

### D bge-m3, English question

| Question | rank | top-1 score | top-1 document | ms |
|---|---|---|---|---|
| leave-5y | 1 | 0.710 | hr/annual-leave-policy.md | 19 |
| fuel | 1 | 0.655 | customer/pricing-and-surcharges.md | 19 |
| customs | 1 | 0.745 | compliance/customs-clearance-guide.md | 20 |
| parcel | 1 | 0.582 | customer/customer-support-faq.md | 18 |
| tms-rto | 1 | 0.684 | operations/business-continuity-plan.md | 19 |
| insurance | 1 | 0.728 | compliance/subcontractor-carrier-handbook.md | 20 |
| rest | 1 | 0.712 | hr/driver-working-hours.md | 19 |
| forklift | 1 | 0.728 | safety/warehouse-safety-rules.md | 19 |
| france (unrelated) | - | 0.349 | hr/expense-reimbursement.md | 22 |
| worldcup (unrelated) | - | 0.297 | compliance/data-protection-policy.md | 22 |
| poem (unrelated) | - | 0.358 | operations/fleet-maintenance-schedule.md | 21 |

