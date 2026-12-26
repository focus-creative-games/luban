# Text-source record editing

`RecordEditor.Begin(args, session.SourceFiles)` enables explicit source snapshots before schema and
data loading. The loader reads each input from the captured bytes and records its file,
loader format, input selector and original, unfiltered record ordinal. Snapshots/queries
expose this address as `origin`. Ignored/tag-filtered rows never change these addresses.

`RecordEditor.Run(session, ctx, args, ...)` accepts 1..1000 `RecordEdit` operations. These extend preview operations
(`replace`, `addRecord`, `removeRecord`) with optional `sourceFile` and `sourceSelector`.
Operations select the current effective record by typed key or `recordIndex`; later
operations see key changes/additions/removals made by earlier operations. A replace path
is a JSON Pointer; empty string replaces a whole record object. `checkExpected` guards
the selected old value, including explicit null.

An addition must have an unambiguous destination. `sourceFile` is absolute or relative
to dataDir, and must belong to an already registered table input. A new single-record
file can be created inside an existing directory input. Multiple files/selectors require
an explicit destination. Editing does not modify table registration or schema. Private
input names, missing parent directories, symbolic links and read-only files are rejected.

The first built-in writers support `.json`, `.yml`, `.yaml`, `.xml`, `.csv` and `.tsv`.
Binary sources (including all Excel workbook formats) and other source formats remain
read-only. Static text is not assumed to be reversible merely because it has a text
encoding: Lua programs, Lite streams and Unity assets have no writer in this edition.
CSV/TSV writes require horizontal, single-row records; changed fields must be scalar.
YAML anchors/aliases, merge keys, custom tags and multiple documents are refused.
Structural YAML rewrites containing uncommon implicit scalar types are also refused;
ordinary numbers/booleans and quoted strings retain their types.

Writers implement `ITextDataEditor` and are registered by `TextDataEditorAttribute`.
They receive final net record mutations and return candidate bytes without doing I/O.
Known schema fields merge into the original raw data, retaining tag controls, aliases,
unselected variants and unknown members. JSON/YAML scalar updates patch their source
spans; structural changes can reformat the containing object/array and comments inside
that rewritten container. XML retains surrounding nodes/attributes/comments; replacing
a map or changing a collection's cardinality rebuilds that container. CSV/TSV patches
selected cells/rows. UTF-8 and BOM-marked UTF-16 are supported; legacy encodings are
refused rather than silently converted. Original BOM and newline style are retained.

Before writing, the service:

1. Checks original file hashes and optional `expectedFileHashes` guards.
2. Prepares every text candidate and runs the existing in-memory preview validation.
3. Reloads the candidates through their original loaders using an in-memory overlay,
   recompiles schema and reruns validation/required checks, without output targets.
4. Compares the reloaded effective data with the expected preview to detect writer
   mismatches and unintended changes in other table views.
5. Checks source hashes again, stages all changed files beside their destinations and
   replaces individual files atomically, retaining rollback backups during the batch.

`RecordEditOptions.DryRun` performs all checks without filesystem writes. An unchanged
request returns `noChanges: true`, `applied: false`. A failed validation/guard never starts
the commit. Ordinary commit I/O failures roll back earlier replacements. If concurrent
changes prevent rollback, the error reports recovery backup paths and preserves them.
This is not a crash-durable multi-file database transaction; do not forcibly terminate
the process during commit. Source files modified by this operation are listed with old
and new SHA-256 content hashes for detecting source content changes.

Results include the semantic preview, original/candidate validation, file list,
`dryRun`, `noChanges` and `applied`. `commitState` distinguishes `notStarted`, `committed`,
`rolledBack` and `rollbackIncomplete`; the last sets `recoveryRequired: true`.
Allow the CLI process to finish once file replacement starts. The operation never generates runtime outputs.
Field-invalid data can be repaired if the initial records still parse and index;
initial parse/duplicate-index failures must be corrected before record selection.

Candidate parsing uses a child session and independent source overlays/diagnostics.
Preview/edit validation does not replace the original dataset or reset its report.
