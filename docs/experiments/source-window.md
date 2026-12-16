# Experiment: width of the sources score window

Run: 2026-12-16 08:45. bge-m3, TopK 4, MinScore 0.45, 16 answerable questions (8 English + 8 Turkish) on the persistent database. A document is listed as a source when its best chunk scores within the window of the best chunk overall.

| Window | expected document still listed | avg documents listed |
|---|---|---|
| none (all retrieved) | 16/16 | 2.81 |
| 0.03 | 15/16 | 1.12 |
| 0.05 | 15/16 | 1.19 |
| 0.08 | 16/16 | 1.50 |
| 0.10 | 16/16 | 1.75 |
| 0.15 | 16/16 | 2.31 |
| 0.20 | 16/16 | 2.62 |

## Per question: best score, expected document's score, gap, and every document with its score

- **leave-5y [en]**: best 0.710, expected 0.710 (gap 0.000). Documents: hr/annual-leave-policy.md 0.710
- **leave-5y [tr]**: best 0.674, expected 0.674 (gap 0.000). Documents: hr/annual-leave-policy.md 0.674, hr/driver-working-hours.md 0.559
- **fuel [en]**: best 0.655, expected 0.655 (gap 0.000). Documents: customer/pricing-and-surcharges.md 0.655, customer/claims-and-damage-policy.md 0.458
- **fuel [tr]**: best 0.611, expected 0.611 (gap 0.000). Documents: customer/pricing-and-surcharges.md 0.611, operations/service-levels.md 0.504, customer/claims-and-damage-policy.md 0.496, hr/expense-reimbursement.md 0.483
- **customs [en]**: best 0.745, expected 0.745 (gap 0.000). Documents: compliance/customs-clearance-guide.md 0.745, operations/warehouse-receiving-procedure.md 0.602, compliance/subcontractor-carrier-handbook.md 0.570
- **customs [tr]**: best 0.668, expected 0.668 (gap 0.000). Documents: compliance/customs-clearance-guide.md 0.668, compliance/dangerous-goods-policy.md 0.582, operations/warehouse-receiving-procedure.md 0.580, compliance/subcontractor-carrier-handbook.md 0.578
- **parcel [en]**: best 0.582, expected 0.582 (gap 0.000). Documents: customer/customer-support-faq.md 0.582, customer/claims-and-damage-policy.md 0.566, customer/pricing-and-surcharges.md 0.548, safety/warehouse-safety-rules.md 0.531
- **parcel [tr]**: best 0.551, expected 0.492 (gap 0.059). Documents: customer/claims-and-damage-policy.md 0.551, safety/warehouse-safety-rules.md 0.525, compliance/dangerous-goods-policy.md 0.501, customer/customer-support-faq.md 0.492
- **tms-rto [en]**: best 0.684, expected 0.684 (gap 0.000). Documents: operations/business-continuity-plan.md 0.684, it/tms-user-faq.md 0.525
- **tms-rto [tr]**: best 0.625, expected 0.625 (gap 0.000). Documents: operations/business-continuity-plan.md 0.625, it/tms-user-faq.md 0.500
- **insurance [en]**: best 0.728, expected 0.728 (gap 0.000). Documents: compliance/subcontractor-carrier-handbook.md 0.728
- **insurance [tr]**: best 0.581, expected 0.581 (gap 0.000). Documents: compliance/subcontractor-carrier-handbook.md 0.581, customer/claims-and-damage-policy.md 0.529, hr/onboarding-checklist.md 0.461
- **rest [en]**: best 0.712, expected 0.712 (gap 0.000). Documents: hr/driver-working-hours.md 0.712, hr/expense-reimbursement.md 0.652, hr/onboarding-checklist.md 0.564
- **rest [tr]**: best 0.669, expected 0.669 (gap 0.000). Documents: hr/driver-working-hours.md 0.669, hr/expense-reimbursement.md 0.581, hr/onboarding-checklist.md 0.522
- **forklift [en]**: best 0.728, expected 0.728 (gap 0.000). Documents: safety/warehouse-safety-rules.md 0.728, operations/warehouse-receiving-procedure.md 0.467, hr/annual-leave-policy.md 0.457
- **forklift [tr]**: best 0.700, expected 0.700 (gap 0.000). Documents: safety/warehouse-safety-rules.md 0.700, hr/annual-leave-policy.md 0.528, operations/warehouse-receiving-procedure.md 0.521, operations/business-continuity-plan.md 0.482
