# Parsed-data inspection

`DataInspection.Capture` reads an already loaded `GenerationContext` without generating
files or converting localization keys to text. `Query` supports typed index keys,
record indexes, exact filters and projected fields. Results use deterministic input row
order and expose total matches, offset, limit and `hasMore` (limit: 1..1000).

Query/projection paths are JSON Pointers: `/name`, `/rewards/0/count`, `/attrs/0/1`.
Empty string selects the entire record. The map representation is an array of `[key,value]`
pairs; enum values are numbers, sets have canonical order and polymorphic beans carry
`$type`. Source maps use these pointers and retain the original input field/cell location.
Projection returns an object keyed by the requested pointers.

`SchemaJsonExporter` version 3 adds a resolved type tree to each field: kind, nullability,
bean/enum definition name, effective tags, nested element/key types and compiled validators.
Reference validators expose resolved target table/index/optional-default metadata through
`IReferenceValidator`. Tables expose resolved value types and effective index definitions.
`Build(ctx, includeNonExported: true)` includes nonexported definitions and marks export
decisions; code-target export keeps its existing exported-definition scope.

`ReferenceInspection` walks actual records, including nested collections and map keys.
Each declared reference alternative records its value, source, target, resolution and
the first selected alternative. Optional default references are omitted. Reverse queries
list all `targetKeys` when a union subindex matches multiple records and mark
`targetAmbiguous`; a single `targetKey` is returned only for a unique target. Reverse queries
can include all alternatives or only selected edges. These describe explicit `ref` rules;
they do not infer dependencies from game code, custom validators or resource paths.

All operations inspect the effective data after tag selection. They do not read ignored
rows or rows excluded by the current tag filters. Schema source granularity is inherited
from the schema loader (usually file or sheet, rather than an invented field line).
