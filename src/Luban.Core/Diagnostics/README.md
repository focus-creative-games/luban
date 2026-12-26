# Validation evidence, version 1

Each explicit `RunSession` owns a `ValidationSession`. Built-in validators report failures through
`DataValidatorContext.Fail`; JSON reports collect typed values, rule names, record keys,
field paths, source locations and expected constraints without parsing logger output.

The default pipeline records schema compilation, data parsing, index construction and all
declared field validators. `checks[].status` is one of:

| Status | Meaning |
| --- | --- |
| `passed` | Applicable checks ran without errors or skipped invocations. |
| `failed` | A constraint failed. |
| `error` | A validator or its provider threw an exception. |
| `skipped` | An applicable invocation was skipped, such as an unchecked row or missing path root. |
| `blocked` | An earlier stage prevented execution, or data was never loaded. |
| `notApplicable` | No declared rule or no applicable values. |

`executed`, `skipped`, `failures` and `unit` describe check counts. Type/index stage counts
are per table; field validator counts are per invocation, including nested containers.
The `index` category also includes collection index validators.

`validation.requiredChecks` is a comma-separated list of checks that must reach `passed`.
Unknown, skipped, blocked, failed and inapplicable checks do not satisfy it. Requirements
are checked even when validation aborts. The default pipeline suppresses output targets
when a required check is unmet.

`validation.maxDiagnostics` defaults to 1000 and must be positive. Every failure is counted;
the report retains the first N items in deterministic table/key/field order. Check counters
and `totalDiagnostics`, `omittedDiagnostics`, `truncated` remain available after truncation.
Parsing can stop at the first invalid row within a file; other independent file/table tasks
are joined and their available exceptions collected. Downstream checks remain blocked.

`scope` records target/groups, requested/loaded/exported tables, variants, tag filters,
time zone, resource/text settings and row counts. Tag-filtered rows are excluded before
indexing/field validation; `unchecked` skips field validators. Ignored rows are discarded
by loaders and are not part of loaded-row counts. This is execution evidence, not an
immutable snapshot of input file contents.

Excel sources report actual available cells (compound values can share a containing cell).
JSON sources report actual selected properties, including aliases and variants. Other
loaders retain the coarser source information they provide. `precision` describes the
available granularity; `proposed` identifies in-memory preview values.

Custom validators use `DataValidatorContext.Fail` or `DataValidatorBase.Fail` for detailed
diagnostics. The context carries an immutable record/field position. Logger output alone
does not report a failed validation. Original and candidate runs have separate reports.
