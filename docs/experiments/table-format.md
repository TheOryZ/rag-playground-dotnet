# Experiment: tables as markdown or as sentences

Run: 2026-12-17 01:02. llama3.2:3b, temperature 0, 3 runs per cell, retrieval from the persistent database. Same chunks, only the table rows differ: `| B | 4 hours |` (markdown, as stored) against `Zone: B; Maximum stay: 4 hours.` (a sentence per row).

| Question | markdown: correct / refused / wrong | sentences: correct / refused / wrong |
|---|---|---|
| parking-b [en] | 0 / 3 / 0 | 0 / 3 / 0 |
| parking-b [tr] | 0 / 3 / 0 | 0 / 3 / 0 |
| locker-large [en] | 0 / 3 / 0 | 0 / 3 / 0 |
| locker-large [tr] | 0 / 3 / 0 | 0 / 3 / 0 |
| cafeteria [en] | 3 / 0 / 0 | 3 / 0 / 0 |
| cafeteria [tr] | 3 / 0 / 0 | 3 / 0 / 0 |

Totals: markdown 6 correct, 12 refused, 0 wrong; sentences 6 correct, 12 refused, 0 wrong.

## Conclusion

The hypothesis is rejected: writing each table row as a sentence changes nothing (6 correct, 12 refused, 0 wrong in both formats). The right chunk is retrieved and the model sees the row (`Zone: B; Maximum stay: 4 hours.`) and still replies NOT_IN_DOCUMENTS, so the refusals come from the 3B model's limits, not from the table format. Tables stay as markdown. A stronger model through routing is the remaining lever; it was not measured for these questions because the Gemini free-tier daily quota (500 requests) was exhausted on the day of this run.

## Expected-document chunk as the model saw it (sentence format)
- **parking-b [en]**: Visitors must register at the gate before parking. The maximum stay depends on the parking zone, as listed in the table below. Vehicles that exceed the maximum stay are reported to the gate office on the same day. /  / Zone: A; Maximum stay: 2 hours. / Zone: B; Maximum stay: 4 hours. / Zone: C; Maximum stay: 8 hours.
- **parking-b [tr]**: Visitors must register at the gate before parking. The maximum stay depends on the parking zone, as listed in the table below. Vehicles that exceed the maximum stay are reported to the gate office on the same day. /  / Zone: A; Maximum stay: 2 hours. / Zone: B; Maximum stay: 4 hours. / Zone: C; Maximum stay: 8 hours.
- **locker-large [en]**: Each parcel is assigned to the smallest locker that fits it. The maximum weight and dimensions per size are listed below. /  / Size: Small; Maximum weight: 3 kg; Maximum dimensions: 35 x 25 x 10 cm. / Size: Medium; Maximum weight: 10 kg; Maximum dimensions: 40 x 30 x 20 cm. / Size: Large; Maximum weight: 20 kg; Maximum dimensions: 60 x 40 x 40 cm.
- **locker-large [tr]**: Each parcel is assigned to the smallest locker that fits it. The maximum weight and dimensions per size are listed below. /  / Size: Small; Maximum weight: 3 kg; Maximum dimensions: 35 x 25 x 10 cm. / Size: Medium; Maximum weight: 10 kg; Maximum dimensions: 40 x 30 x 20 cm. / Size: Large; Maximum weight: 20 kg; Maximum dimensions: 60 x 40 x 40 cm.
- **cafeteria [en]**: The depot cafeteria opens at 07:45 on weekdays and closes at 15:30. Hot meals are served until 14:00. Vending machines in the lobby are available around the clock for all depot staff.
- **cafeteria [tr]**: The depot cafeteria opens at 07:45 on weekdays and closes at 15:30. Hot meals are served until 14:00. Vending machines in the lobby are available around the clock for all depot staff.
