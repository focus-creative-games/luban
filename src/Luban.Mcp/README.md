# Luban.Mcp

stdio MCP Server for Luban: inspect parsed data/schema, locate sources, validate,
compare snapshots, reverse-query references, preview changes, generate and search docs.

## Build

Preferred (with sibling `luban_examples`):

```bash
# Windows
luban_examples/Tools/build-luban.bat

# macOS / Linux
luban_examples/Tools/build-luban.sh
```

Outputs under `luban_examples/Tools/`:

- `Luban/` — main generator
- `Luban.Agent/` — agent CLI
- `Luban.Mcp/` — this MCP server

Or from the luban repo:

```bash
dotnet build src/Luban/Luban.csproj -c Release -o <out>/Luban
dotnet build src/Luban.Agent/Luban.Agent.csproj -c Release -o <out>/Luban.Agent
dotnet build src/Luban.Mcp/Luban.Mcp.csproj -c Release -o <out>/Luban.Mcp
```

## Env

- `LUBAN_AGENT_DLL` — path to `Luban.Agent.dll`
- `LUBAN_DLL` — path to `Luban.dll`
- `LUBAN_DOC` — path to `luban-doc/docs`

## Tools

| Tool name | Parameters / purpose |
| --- | --- |
| `list_tables`, `get_schema`, `describe` | Compiled schema and resolved type trees |
| `query_data`, `locate_source` | Structured `query`: table, typed key, JSON Pointer filters/projection, pagination |
| `list_profiles` | Named execution profile summaries |
| `validate` | Structured `options`: variants, tags, xargs, requiredChecks, maxDiagnostics |
| `create_snapshot`, `semantic_diff` | Complete parsed snapshot / compare a saved snapshot with current data |
| `find_references` | Incoming explicit `ref` edges, including alternatives and nested values |
| `preview_changes` | In-memory typed operations with candidate validation, diff and reference impacts |
| `edit_records` | Write actual JSON/YAML/XML/CSV/TSV records after original-loader validation; supports dryRun/version guards |
| `generate_configured` | Generate using structured options and/or a named profile |
| `generate` | Compatibility entry point accepting an argument string |
| `search_docs` | Search local markdown |

Inspection tools accept `conf`, optional `profile`, optional structured `options`, and
an optional `agentDll` override. With no profile/target override, the target defaults to
`all`. A profile's target is preserved unless the caller explicitly supplies another.
Typed objects/arrays are advertised through `tools/list` JSON schemas. Agent requests
are sent as UTF-8 JSON on stdin, avoiding shell quoting and command-line length limits.

Example `query_data` arguments:

```json
{
  "conf": "/project/luban.conf",
  "profile": "ci",
  "options": { "variants": { "default": "en" } },
  "query": {
    "table": "TbItem",
    "filters": [{ "path": "/price", "op": "ge", "value": 100 }],
    "fields": ["/id", "/name", "/price"],
    "offset": 0,
    "limit": 50
  }
}
```

Example `generate_configured` arguments:

```json
{
  "conf": "/project/luban.conf",
  "profile": "client",
  "options": {
    "codeTargets": ["cs-bin"],
    "dataTargets": ["bin"],
    "outputCodeDir": "Generated/Code",
    "outputDataDir": "Generated/Data",
    "requiredChecks": ["type", "index", "ref"]
  },
  "strict": true
}
```

Structured/profile resource and output paths resolve relative to `luban.conf`.
Use structured options in `validate` instead of compatibility `extraArgs`; the two
forms cannot be combined. `generate` remains available for existing integrations.

Tool responses wrap the backend JSON as `report`; `ok` respects both the process exit
code and `report.ok`. Captured stdout is omitted when it duplicates a parsed report.
Fallback logs are bounded and expose truncation flags. Cancellation stops the child
process tree for ordinary read/generation calls. `edit_records` uses cooperative cancellation
before commit and lets active file replacement finish instead of killing the writer.
Query/reference/diff/preview results also disclose their own limits,
scope, skipped/blocked checks and incomplete analysis.

After building the solution, run `python tests/scripts/agent-smoke.py --mcp` to verify
tool discovery, structured schemas, UTF-8 requests and actual backend calls.

`edit_records` is explicitly advertised with `readOnlyHint: false` and `destructiveHint:
true`. Arguments include `conf`, `edits`, optional `profile`/`options`, and `editOptions`:

```json
{
  "conf": "/project/luban.conf",
  "profile": "ci",
  "edits": [{ "table": "TbItem", "key": 1001, "path": "/price", "value": 50, "checkExpected": true, "expected": 30 }],
  "editOptions": { "dryRun": true }
}
```

Use the returned `files[].beforeHash` in `editOptions.expectedFileHashes` for a subsequent
save. Source destinations for additions are restricted to registered table inputs;
`sourceFile` is relative to dataDir or absolute. Binary/Excel sources are always refused.
CSV/TSV writes cover scalar fields in horizontal single-row records. Unsupported YAML
features and script/Unity-asset inputs remain read-only. A normal edit saves by default;
`editOptions.dryRun` performs validation and plans files without saving. Results include
`applied`, `commitState`, `recoveryRequired`, candidate validation, diff and source hashes.

See documentation: `docs/ai/mcp` in luban-doc.
