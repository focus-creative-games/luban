# Luban test suite

Self-contained fixtures and goldens for `src/Luban.Tests`.

## Layout

- `fixtures/` — input schemas and source data (prefer text formats)
- `golden/` — expected data-target outputs
- `scripts/update-goldens.ps1` / `update-goldens.sh` — regenerate goldens via Luban CLI

## Run

```bash
dotnet test src/Luban.Tests/Luban.Tests.csproj
```

Public Agent CLI workflows (profiles, typed queries, field sources, validation evidence,
semantic diffs and read-only previews) can be checked after building the solution:

```bash
dotnet build src/Luban.sln
python tests/scripts/agent-smoke.py
```

Use `--configuration Release` for Release outputs. The process checks use temporary
inputs, including non-ASCII paths with spaces, and verify that previews preserve input
files. They also check command discovery, per-command request schemas, help aliases and the response envelope schema.

## Generated-code CI

The .NET job builds the current generator, runs the data-target golden tests and
generates fresh artifacts from `fixtures/smoke` and `fixtures/core`. Java and
TypeScript use the latter to exercise polymorphism, singleton and indexed list
tables, and read-only table access. Separate Linux jobs consume
those artifacts with Java, Node.js (JS and TS), Go, Rust, C++, Dart, Python,
PHP, Lua, protoc and flatc. The runtime sources come from the example repository
at the revision in `.github/workflows/ci.yml`. The suite also checks CLI strict
validation diagnostics, Agent queries and self-description.

To reproduce one group on Linux, build the generator, choose an empty output
directory and run the corresponding toolchain with the same example revision:

```bash
dotnet build src/Luban/Luban.csproj -c Release
python3 tests/codegen/generate.py src/Luban/bin/Release/net10.0/Luban.dll /tmp/luban-generated
bash tests/codegen/verify.sh go /tmp/luban-generated ../luban_examples
```

The workflow contains each group's setup, including the Gson jar for Java and
the `/gen` import directory used by the Dart generator. Engine projects run
outside this matrix.

## Execution dependency checks

```bash
python tests/scripts/check-runtime-dependencies.py
```

This check forbids ambient session/manager accessors and thread-local business state.
RunSession tests exercise independent concurrent runs, per-target type mappers across
awaits, fixed assembly discovery, constructor-injected behaviours, captured date time zones, immutable record positions
and parallel previews that leave baseline data, overlays and validation reports intact.
