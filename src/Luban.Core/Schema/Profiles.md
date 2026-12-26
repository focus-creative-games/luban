# Named execution profiles

Optional `profiles` in `luban.conf` maps case-sensitive names to `RunProfile` objects:

```json
{
  "profiles": {
    "ci": {
      "target": "server",
      "variants": { "default": "en" },
      "requiredChecks": ["schema", "type", "index", "ref"],
      "maxDiagnostics": 1000,
      "xargs": { "pathValidator.rootDir": "Assets" },
      "codeTargets": ["cs-bin"],
      "dataTargets": ["bin"],
      "outputCodeDir": "Generated/Code",
      "outputDataDir": "Generated/Data"
    }
  }
}
```

Profiles can also set `schemaCollector`, `pipeline`, `timeZone`, `outputTables`,
`includeTags`, and `excludeTags`. Profiles do not inherit from other profiles.
An unknown profile fails; it does not silently select defaults.

Hosts resolve configuration xargs, then a named profile, then structured options,
then explicit CLI overrides. Dictionary entries merge by key; explicitly provided
lists replace existing lists (an empty list clears them). Null/omitted options inherit.
Unknown structured option properties and invalid required-check entries are rejected.

Profile/structured `outputCodeDir`, `outputDataDir`, `pathValidator.rootDir` and
`l10n.textFile.path` resolve relative to the configuration directory. Text-file selectors
such as `*@Data/texts.json` retain their selector. Explicit CLI `-x` paths keep their
existing working-directory interpretation. Other module options retain their module-specific semantics.

Profiles are settings, not cached validation results. Every call resolves schema/data
and validates its own effective inputs. Read-only Agent modes never run code/data
output targets, even if their selected profile defines generation targets.
