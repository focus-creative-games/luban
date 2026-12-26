# Semantic differences and in-memory previews

Snapshot format version 1 contains the compiled schema, execution scope, parsed table
records, source maps and explicit reference edges. `SemanticDiff.ReadSnapshot` accepts
a raw snapshot or the `result` of an Agent snapshot response.

`SemanticDiff.Compare` reports `scope`, `schema`, `added`, `removed`, `modified` and
`tags` changes. It pairs map rows by their primary key and union-index list rows by
their complete index tuple. Independently unique multi-index lists pair by their first
index. Singleton rows have a fixed identity. Lists without indexes use row positions;
their reordering is therefore a data change. Key changes become removal/addition.
Changing an index definition prevents pairing across the two table definitions.

Keyed row reordering, object property ordering, nonordered map ordering and set ordering
do not cause data differences. Ordered maps and lists preserve order. Schema comparison
includes effective types, validators, indexes and export decisions, excluding comments
and source paths. Scope changes are explicit and counted. Each field change has a JSON
Pointer, old/new existence flags, values and available sources. A limit (1..10000) bounds
returned details, while total/omitted counts remain exact.

`ChangePreview.Run` copies the effective parsed snapshot, applies up to 1000 operations,
then reparses all effective records through the JSON loader, rebuilds table indexes and
runs validators. It never writes input files or invokes output targets.

* `replace`: select exactly one record by key/index and replace an existing JSON Pointer
  (empty pointer replaces the entire object).
* `addRecord`: supply a complete object; index fields are read from it.
* `removeRecord`: select exactly one record; do not specify a field path.

`checkExpected: true` compares the selected current value with `expected`, including
explicit null, before applying that operation. Operations execute in request order.
Unknown fields and operations fail instead of being silently ignored by the JSON loader.
Candidates use the snapshot representation: numeric enums, map pairs, canonical sets and
`$type` for polymorphic values. Newly proposed values carry `source.proposed: true`.

The response distinguishes baseline validation from candidate validation. A failure to
parse/build indexes leaves downstream checks blocked. `candidateParsed`,
`candidateIndexed` and `impactAnalysisCompleted` disclose the achieved stages. Ambiguous
duplicate identities can make semantic pairing unavailable; `diffUnavailableReason`
explains this while retaining the original index diagnostic. A diff of an unparsed
candidate describes the proposed values, rather than claiming they are valid data.

Impacts are direct, declared incoming `ref` edges to changed/removed records. Counts are
independent of detail limits. They include alternative references and are not a proof of
transitive effects in game code, resource bundles or arbitrary custom validation logic.
