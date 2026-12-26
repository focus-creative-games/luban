# C# formatting

Run from the repository root (or invoke the script by its path):

```bash
python tests/scripts/format-csharp.py
python tests/scripts/format-csharp.py --check
```

The first command fixes all tracked/unignored C# sources in this repository. The second
checks the same files without changing them and is required by CI. This includes tests,
runtime support sources excluded from compilation, and code-generation smoke programs.
Build output, XML schemas, project files and data fixtures are not formatting targets.

The script restores the pinned local tools from `.config/dotnet-tools.json`, uses SDK
diagnostic IDE0011 to add required control-flow braces, then runs CSharpier 1.4.3 for
consistent layout. CSharpier configuration lives in `.csharpierrc.json`: four spaces,
120-column preferred width, existing line-ending style. EditorConfig supplies matching
IDE preferences; the former duplicate `src/.editorconfig` was removed to avoid drift.

* Put each executable statement on its own line.
* Use braces for `if`, `foreach`, `for`, `while`, and other embedded control-flow bodies.
* Expand executable blocks, including `try`/`catch`/`finally` and nontrivial accessors.
* Keep simple auto-properties compact: `public int X { get; set; }` and
  `public int X { get; private set; }`.
* Keep comments, directives and literal values intact. Review the diff after formatting;
  passing a formatter is not a substitute for reviewing unexpected changes.

The temporary project created by the script is only a syntax-analysis workspace. It
does not replace the solution used for compilation/testing or add product dependencies.
CSharpier's normal syntax validation remains enabled. Formatting never disables it.

Editors can use the [CSharpier integration](https://csharpier.com/docs/Editors), which
respects the repository's pinned version and configuration. See its
[configuration reference](https://csharpier.com/docs/Configuration) for supported options.
