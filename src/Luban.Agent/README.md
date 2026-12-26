# Luban.Agent

Agent-oriented CLI for Luban: inspect compiled schema/data, locate sources, validate,
compare semantic snapshots, reverse-query references and preview changes.

Keeps the main `Luban` tool focused on generation. This host always prints a single
`AgentResult` JSON document on **stdout**.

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

MCP sends an `InspectionRequest` JSON document through stdin using `--requestStdin` alone:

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

Build the solution, then run `python tests/scripts/agent-smoke.py` for process-level checks
or append `--mcp` to include real MCP protocol calls.

## Exit codes

| Code | Meaning |
|------|---------|
| 0 | OK |
| 1 | Data / validation |
| 2 | Schema / config |
| 3 | Usage |
| 4 | Internal |

See also: `Luban.Mcp` (IDE MCP) and main `Luban` (`--errorFormat json` for generate).
