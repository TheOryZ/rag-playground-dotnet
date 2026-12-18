# Experiment: rule-based sensitivity scanner on the synthetic dataset

Date: 2026-12-18. Code: `src/RagPlayground.Core/Review/SensitivityScanner.cs`. Tests: `tests/RagPlayground.Tests/Review/ScannerDatasetTests.cs` (deterministic, no model, no network).

**Method.** Every document of `data/kestrel-haul` (26: 24 internal, 2 confidential; markdown, Word, PDF) and `data/kestrel-haul-tr` (9 Turkish markdown translations) is scanned as if it had **no** confidentiality marker. The scanner is the safety net for uploads (ADR-0011); the marker stays the rule.

## Result (after the two fixes below)
| Set | Documents | Flagged | True (really sensitive) | False alarms | Misses |
|---|---|---|---|---|---|
| `kestrel-haul` (English) | 26 | 2 | 2 (`hr/salary-bands.md`, `hr/disciplinary-case-log.md`) | 0 | 0 |
| `kestrel-haul-tr` (Turkish) | 9 | 0 | 0 | 0 | 0 |

Signals seen: `salary-amount` on the salary bands (and its pay review/bonus text), `disciplinary-wording` on the case log ("written warning", "Dismissal", "Disciplinary").

## What the first run found (two real rule defects, both fixed, each with a unit test first)
1. **A miss:** `hr/salary-bands.md` was **not** flagged. Its figures ("2,300 to 2,900") have no currency symbol next to them; the currency is stated once in a sentence above ("gross monthly salaries in EUR"). The amount rule only looked at figures with a currency symbol. Fix: a second path of the rule: a salary word with at least three thousands-separated figures within 300 characters.
2. **A false alarm:** the Turkish `compliance/subcontractor-carrier-handbook.md` was flagged because of "fesih". That word means termination of *any* contract (here: with subcontractors), not an employee dismissal. Fix: "fesih" alone is no longer a disciplinary word ("işten çıkarma" stays).

## Limits (read these before trusting the numbers)
- **The rules were adjusted after seeing this dataset.** The 0 false alarms and 0 misses above are therefore a best case, not an estimate of real-world accuracy. Both fixes came from reading the dataset's own wording.
- **Synthetic, short, small:** 35 documents written for a demonstration, English and Turkish only. Real documents (long contracts, tables, scans) will produce both false alarms and misses.
- **Patterns, not understanding:** an HR document that talks about pay without amounts, or sensitive content in other wording or languages, will not be flagged. A flagged document is a question to a human, not a verdict.
- **The checksums** (Turkish national ID, IBAN mod-97) remove most random digit sequences; they do not prove a number belongs to a person.
- **Text only:** a scanned PDF without text is not readable (the loader reports it); images are not scanned.
