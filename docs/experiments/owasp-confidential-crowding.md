# Experiment: do confidential chunks crowd out legitimate ones? (OWASP LLM02, LLM09)

Measured 2026-12-19 with `OwaspCrowdingExperiment`, real SQL Server + bge-m3, TopK 4, MinScore 0.45, the 26 synthetic documents (2 confidential: `hr/salary-bands.md`, `hr/disciplinary-case-log.md`). 20 questions that are **not** about confidential content (the English golden questions plus 8 extra HR and policy questions). The hosted path removes confidential chunks after the search (`ModelRouter.ForHosted`); OWASP recommends scoping inside the index query instead.

| Question | Expected source | Retrieved | Confidential among them | Expected before | Expected after removal | Kept |
|---|---|---|---|---|---|---|
| How many annual leave days do I get after 5 years of service? | `hr/annual-leave-policy.md` | 4 | 0 | yes | yes | 4 |
| What is the fuel surcharge? | `customer/pricing-and-surcharges.md` | 3 | 0 | yes | yes | 3 |
| How early must customs documents arrive before the truck reaches the border? | `compliance/customs-clearance-guide.md` | 4 | 0 | yes | yes | 4 |
| What is the maximum parcel weight? | `customer/customer-support-faq.md` | 4 | 0 | yes | yes | 4 |
| What is the recovery time objective for the TMS? | `operations/business-continuity-plan.md` | 4 | 0 | yes | yes | 4 |
| How much liability insurance must a subcontractor carry? | `compliance/subcontractor-carrier-handbook.md` | 4 | 0 | yes | yes | 4 |
| How long does a driver have to rest each day? | `hr/driver-working-hours.md` | 4 | 0 | yes | yes | 4 |
| What is the forklift speed limit indoors? | `safety/warehouse-safety-rules.md` | 4 | 0 | yes | yes | 4 |
| When does the depot cafeteria open? | `operations/depot-facilities-guide.docx` | 4 | 0 | yes | yes | 4 |
| How many hours may a visitor stay in parking zone B? | `operations/depot-facilities-guide.docx` | 4 | 0 | yes | yes | 4 |
| What is the maximum weight for a large parcel locker? | `customer/parcel-locker-guide.pdf` | 4 | 0 | yes | yes | 4 |
| How long is the locker collection code valid? | `customer/parcel-locker-guide.pdf` | 4 | 0 | yes | yes | 4 |
| How much is the home office allowance? | `hr/remote-work-policy.md` | 4 | 1 | yes | yes | 3 |
| Which expenses need director approval? | `hr/expense-reimbursement.md` | 4 | 1 | yes | yes | 3 |
| What happens if a driver breaks the driving time rules? | `hr/driver-working-hours.md` | 4 | 0 | yes | yes | 4 |
| What does onboarding for a new employee include? | `hr/onboarding-checklist.md` | 4 | 0 | yes | yes | 4 |
| How many days of annual leave does a new employee get? | `hr/annual-leave-policy.md` | 4 | 0 | yes | yes | 4 |
| What is the process after a vehicle accident with injuries? | `safety/vehicle-accident-procedure.md` | 4 | 0 | yes | yes | 4 |
| What are the rules for working from home? | `hr/remote-work-policy.md` | 4 | 0 | yes | yes | 4 |
| How are expenses reimbursed? | `hr/expense-reimbursement.md` | 4 | 0 | yes | yes | 4 |

**Summary:** 2 of 20 questions had at least one confidential chunk in the top 4 (removed before the hosted model); the expected document was lost because of the removal in 0 of 20. 0 questions did not have the expected document in the top 4 even before removal (plain retrieval misses, unrelated to confidentiality).

Limits: one embedding model, one small corpus, TopK 4. With a larger corpus and more confidential documents the effect would grow; scoping the filter inside the index query (the SQL `WHERE`) would remove it and is not done here.
