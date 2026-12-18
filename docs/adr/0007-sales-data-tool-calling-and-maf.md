# ADR-0007: Sales data through tool calling; MAF only when two capabilities exist

- **Status:** Accepted as a direction (2026-12-16). Implemented on 2026-12-18 with MAF from the start, see [ADR-0010](0010-sales-agent.md) (Kadir chose to add MAF immediately instead of first writing a MEAI-only tool loop; the open design questions below are answered there).
- **Deciders:** Kadir Turan

## Context
The playground answers questions from documents. A next step is questions about structured data (sales per region, top customers) held in SQL Server, answered by a model that calls tools.

## Decision
1. **Order of work.** First plain MEAI: a few fixed, parameterised, read-only, row-limited tools (for example `GetSalesTotal(from, to, region)`) registered with `AIFunctionFactory` and `UseFunctionInvocation()`. **Microsoft Agent Framework (MAF) is added when there are two capabilities** (document search as a tool and the sales tools) and something has to choose between them. Tool calling alone does not need MAF.
2. **No free-form SQL from the model (no NL2SQL).** The model only picks a tool and its parameters. Safer, and a 3B model is unreliable at writing SQL.
3. **Sales data may go to the hosted model in this playground.** The local model is too weak for tool calling, and the data is synthetic. This is a playground decision and is **not** a recommendation for real systems: in a real company, sales data (customers, prices, margins) is usually confidential and would stay with a local or private model. The confidentiality marker (ADR-0005, ADR-0008) and the routing rules stay in place, so a table or tool can later be marked confidential and kept local without redesign.
4. **Existing safeguards carry over:** the grounding check should also accept values that appear in tool results; the routing client must handle the several model calls of a tool loop.

## Consequences
- The hosted model sees (synthetic) sales rows. The README states that this is a deliberate playground choice.
- Open design questions for the implementation: where the function-invocation middleware sits relative to `ModelRoutingChatClient`, and how the routing context is passed per call in a tool loop.
