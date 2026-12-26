# Luban.Agent

Agent-oriented CLI for Luban: inspect compiled schema/data, locate sources, validate,
compare semantic snapshots, reverse-query references and preview changes.
It also supports validated record writes to explicitly supported text sources.

Keeps the main `Luban` tool focused on generation. This host always prints a single
`AgentResult` JSON document on **stdout**.

## Command discovery and self-description

Discovery needs no project or `luban.conf`:

```bash
dotnet Luban.Agent.dll help
dotnet Luban.Agent.dll help --name query
dotnet Luban.Agent.dll request-schema --name edit
dotnet Luban.Agent.dll response-schema
dotnet Luban.Agent.dll capabilities
```

No arguments, `--help`, `-h`, and `query --help` also return successful JSON help.
Help includes command summaries, option names/short aliases/types/descriptions,
required request fields, executable stdin request shapes and source-write behavior.
Only `edit` saves source files; start with `--dryRun` or `editOptions.dryRun`.

`request-schema` exports JSON Schema draft 2020-12. Select a command with `--name`,
or omit it for a union of all commands. Schemas describe nested arguments, allowed
fields, operations and pagination/batch limits. Project-specific table, index, type
and reference constraints remain runtime checks. `response-schema` describes the
shared AgentResult envelope; `result` is command-specific (see `help.resultShape`).

All discovery output still uses AgentResult: **extract `result`** before supplying a
schema to a validator. Capabilities advertises tool/catalog/format versions, commands,
limits and exit codes. Structured requests use `--requestStdin` alone; unknown fields,
wrong types and fields unsupported by the selected command return usage exit code 3.
Generate code/data through `Luban.dll --conf luban.conf --profile ci --strict --errorFormat json`.

## Build

```bash
dotnet build src/Luban.Agent/Luban.Agent.csproj -c Release
```

## Usage

```bash
dotnet Luban.Agent.dll capabilities
dotnet Luban.Agent.dll list-tables --conf path/to/luban.conf -t all
dotnet Luban.Agent.dll describe --conf path/to/luban.conf -t all --name TbItem
dotnet Luban.Agent.dll schema --conf path/to/luban.conf -t all
dotnet Luban.Agent.dll validate --conf path/to/luban.conf -t all
```

First positional argument is the mode (also accepted as `--mode`).

## Modes

| Mode | Purpose |
|------|---------|
| `capabilities` | Machine-readable feature list |
| `list-tables` | Table summaries |
| `describe` | One table/bean/enum (`--name` required) |
| `schema` | Full or filtered schema JSON |
| `validate` | Load + validate data, no file output |
| `profiles` | List named profiles from luban.conf (no target required) |
| `query` / `locate` | Query parsed records / return original field locations |
| `snapshot` | Complete parsed snapshot for later comparison |
| `diff` | Compare `--baseline` snapshot JSON with current inputs |
| `references` | Incoming declared reference edges |
| `preview` | Reparse/validate proposed in-memory changes; no file writes |
| `edit` | Save validated record changes to JSON/YAML/XML/CSV/TSV sources |

## Queries and sources

```bash
dotnet Luban.Agent.dll query --conf luban.conf -t all --table TbItem --key 1001
dotnet Luban.Agent.dll locate --conf luban.conf -t all --table TbItem --key 1001 --field /name
dotnet Luban.Agent.dll references --conf luban.conf -t all --table TbItem --key 1001
dotnet Luban.Agent.dll snapshot --conf luban.conf -t all > baseline.json
dotnet Luban.Agent.dll diff --conf luban.conf -t all --baseline baseline.json
dotnet Luban.Agent.dll preview --conf luban.conf -t all --changesFile changes.json
```

`--queryJson` accepts an object with `table`, `key`, `recordIndex`, `filters`, `fields`,
`offset` and `limit`. `key` is a typed JSON scalar or an object of index fields; composite
keys use an object. Filter operators: `eq`, `ne`, `lt`, `le`, `gt`, `ge`, `contains`, `in`.
Fields/filters use JSON Pointers such as `/rewards/0/count`. Projection returns an object
keyed by those pointers. Query/reference page sizes are 1..1000. Sources disclose actual
file/sheet/cell/JSON paths and available precision, including alias/variant selection.

## Profiles and structured requests

`--profile ci` selects a named profile from `luban.conf`. `--optionsJson` accepts typed
overrides. Explicit CLI flags override structured options, which override the named
profile. Lists replace, dictionaries merge, and an explicit empty list clears defaults.
Profile/structured resource and output paths are relative to the config directory;
explicit CLI `-x` paths retain their existing working-directory interpretation.

Agents and scripts send an `InspectionRequest` JSON document through stdin using `--requestStdin` alone:

```json
{
  "mode": "query",
  "conf": "/project/luban.conf",
  "profile": "ci",
  "options": { "target": "server", "requiredChecks": ["type", "index", "ref"] },
  "query": { "table": "TbItem", "key": 1001, "fields": ["/name"], "limit": 100 }
}
```

Other request fields are `name`, `reference`, `baseline`, `changes` and `limit`.
`capabilities` advertises versions, modes, filters and preview operations. Schema JSON
version 3 exposes resolved type trees, validators and reference targets. Agent schema
inspection includes nonexported definitions and marks export decisions.

## Validation evidence and previews

Every completed validation returns structured errors and `validation` evidence: checks,
counts/units, effective scope, required checks and diagnostic truncation. Check statuses
are `passed`, `failed`, `error`, `skipped`, `blocked`, `notApplicable`. Schema-only commands
leave data validation incomplete. `--requireChecks type,index,ref,path` requires each check
to reach `passed`; missing/inapplicable/unknown checks fail. A shared profile with required
data checks also fails a schema-only call; override `requiredChecks: []` for that call.
`--maxDiagnostics` bounds details (default 1000), never the total failure count.

`changes.json` is an array, for example:

```json
[
  { "op": "replace", "table": "TbItem", "key": 1001, "path": "/price", "value": 50, "checkExpected": true, "expected": 30 },
  { "op": "addRecord", "table": "TbItem", "value": { "id": 1002, "price": 20 } },
  { "op": "removeRecord", "table": "TbItem", "key": 1003 }
]
```

Additions must provide every required field. Preview reparses types, rebuilds indexes and
validates effective tables. The response separates baseline/candidate validation, marks
proposed sources, returns a semantic diff and direct declared reference impacts, and
discloses blocked/incomplete/truncated results. It never writes inputs or generates files.
See [core inspection notes](../Luban.Core/Inspection/Changes.md) for identity rules and
limits, and [profile settings](../Luban.Core/Schema/Profiles.md) for the configuration form.

Build the solution, then run `python tests/scripts/agent-smoke.py` for process-level checks.

## Record writes to text inputs

```bash
dotnet Luban.Agent.dll edit --conf luban.conf --profile ci --changesFile edits.json --dryRun
dotnet Luban.Agent.dll edit --conf luban.conf --profile ci --changesFile edits.json
```

The operation reuses preview operations and supports JSON, YML/YAML, XML, CSV and TSV.
Excel/binary formats, Lua/Lite/Unity-asset sources and unsupported text structures are
read-only. CSV/TSV requires horizontal single-row records and scalar changed fields;
YAML anchors, custom tags, merge keys and multiple documents require manual editing.
Text encodings are UTF-8 or BOM-marked UTF-16.

An addition can specify `sourceFile` (absolute or relative to dataDir) and `sourceSelector`
when multiple inputs are possible. The destination must belong to the table's existing
inputs; a new single-record file can be created under a registered input directory.
Omit these fields when there is one unambiguous destination. `replace` uses the original
record address, retaining ignored rows, aliases, unselected variants and unrelated data.
Structural container changes can reformat that container, including its comments.

Structured stdin requests use `mode: "edit"`, `edits: [...]` and optional `editOptions`:

```json
{
  "mode": "edit",
  "conf": "/project/luban.conf",
  "profile": "ci",
  "edits": [{ "table": "TbItem", "key": 1001, "path": "/price", "value": 50, "checkExpected": true, "expected": 30 }],
  "editOptions": { "dryRun": true }
}
```

For a later save, `editOptions.expectedFileHashes` maps source paths to `files[].beforeHash`
from a dry run. `--editOptionsJson` provides the same options to positional CLI calls.
Every candidate is reloaded through its original loader and checked against the expected
effective-data diff before commit. Changed inputs or invalid candidates fail without
starting writes. Ordinary commit I/O failures roll back earlier replacements; result
`commitState`/`recoveryRequired` disclose any incomplete rollback and its recovery backups.
Individual replacements are atomic; the batch is not crash-durable across process/OS
termination. See [record editing details](../Luban.Core/Inspection/RecordEditing.md).

## Exit codes

| Code | Meaning |
|------|---------|
| 0 | OK |
| 1 | Data / validation |
| 2 | Schema / config |
| 3 | Usage |
| 4 | Internal |

Use main `Luban` with `--errorFormat json` for generation.
