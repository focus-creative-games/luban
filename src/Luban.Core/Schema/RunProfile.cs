using Luban.Diagnostics;

namespace Luban.Schema;

/// <summary>Named, explicit execution settings in luban.conf. No command strings or inheritance.</summary>
public sealed class RunProfile
{
    internal RunProfile Fork()
    {
        var copy = (RunProfile)MemberwiseClone();
        copy.OutputTables = OutputTables?.ToList();
        copy.IncludeTags = IncludeTags?.ToList();
        copy.ExcludeTags = ExcludeTags?.ToList();
        copy.Variants = Variants == null ? null : new(Variants, Variants.Comparer);
        copy.Xargs = Xargs == null ? null : new(Xargs, Xargs.Comparer);
        copy.RequiredChecks = RequiredChecks?.ToList();
        copy.CodeTargets = CodeTargets?.ToList();
        copy.DataTargets = DataTargets?.ToList();
        return copy;
    }

    public string Target { get; set; }
    public string SchemaCollector { get; set; }
    public string Pipeline { get; set; }
    public string TimeZone { get; set; }
    public List<string> OutputTables { get; set; }
    public List<string> IncludeTags { get; set; }
    public List<string> ExcludeTags { get; set; }
    public Dictionary<string, string> Variants { get; set; }
    public Dictionary<string, string> Xargs { get; set; }
    public List<string> RequiredChecks { get; set; }
    public int? MaxDiagnostics { get; set; }
    public List<string> CodeTargets { get; set; }
    public List<string> DataTargets { get; set; }
    public string OutputCodeDir { get; set; }
    public string OutputDataDir { get; set; }
}

public static class RunProfileResolver
{
    public static RunProfile FromJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new RunProfile();
        }

        try
        {
            return System.Text.Json.JsonSerializer.Deserialize<RunProfile>(
                json,
                new System.Text.Json.JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true,
                    UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
                }
            ) ?? throw Inspection.DataInspection.Usage("optionsJson must be an object");
        }
        catch (System.Text.Json.JsonException e)
        {
            throw Inspection.DataInspection.Usage("Invalid optionsJson: " + e.Message);
        }
    }

    public static RunProfile Resolve(LubanConfig config, string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return new RunProfile();
        }

        if (config.Profiles != null && config.Profiles.TryGetValue(name, out var profile) && profile != null)
        {
            return profile;
        }

        throw new LubanException("error.cli.profile_not_found", name)
        {
            Diagnostic = new DiagnosticItem
            {
                Category = "cli",
                Code = "error.cli.profile_not_found",
                Message = $"Profile '{name}' does not exist",
            },
        };
    }

    public static Dictionary<string, string> Xargs(LubanConfig config, RunProfile profile)
    {
        if (profile.MaxDiagnostics is < 1)
        {
            throw Inspection.DataInspection.Usage("maxDiagnostics must be positive");
        }

        if (profile.RequiredChecks?.Any(string.IsNullOrWhiteSpace) == true)
        {
            throw Inspection.DataInspection.Usage("requiredChecks cannot contain blank names");
        }

        if (profile.Variants?.Any(p => string.IsNullOrWhiteSpace(p.Key) || p.Value == null) == true)
        {
            throw Inspection.DataInspection.Usage("variants must have nonempty keys and string values");
        }

        if (profile.Xargs?.Any(p => string.IsNullOrWhiteSpace(p.Key) || p.Value == null) == true)
        {
            throw Inspection.DataInspection.Usage("xargs must have nonempty keys and string values");
        }

        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var arg in config.Xargs ?? new())
        {
            var pair = arg.Split('=', 2);
            if (pair.Length != 2 || string.IsNullOrWhiteSpace(pair[0]))
            {
                throw Inspection.DataInspection.Usage($"Invalid xarg '{arg}'");
            }

            if (!result.TryAdd(pair[0], pair[1]))
            {
                throw Inspection.DataInspection.Usage($"Duplicate xarg '{pair[0]}'");
            }
        }
        foreach (var pair in profile.Xargs ?? new())
        {
            result[pair.Key] = pair.Value;
        }

        if (profile.RequiredChecks != null)
        {
            result["validation.requiredChecks"] = string.Join(',', profile.RequiredChecks);
        }

        if (profile.MaxDiagnostics.HasValue)
        {
            result["validation.maxDiagnostics"] = profile.MaxDiagnostics.Value.ToString(
                System.Globalization.CultureInfo.InvariantCulture
            );
        }

        if (profile.OutputCodeDir != null)
        {
            result["outputCodeDir"] = profile.OutputCodeDir;
        }

        if (profile.OutputDataDir != null)
        {
            result["outputDataDir"] = profile.OutputDataDir;
        }
        // Profile paths travel with luban.conf. Explicit CLI overrides retain their existing working-directory semantics.
        foreach (var key in new[] { "outputCodeDir", "outputDataDir", "pathValidator.rootDir", "l10n.textFile.path" })
        {
            if (
                (
                    (profile.Xargs?.ContainsKey(key) ?? false)
                    || key == "outputCodeDir" && profile.OutputCodeDir != null
                    || key == "outputDataDir" && profile.OutputDataDir != null
                )
                && result.TryGetValue(key, out var value)
                && !string.IsNullOrWhiteSpace(value)
            )
            {
                var (file, selector) =
                    key == "l10n.textFile.path" ? Utils.FileUtil.SplitFileAndSheetName(value) : (value, null);
                result[key] =
                    (selector == null ? "" : selector + "@") + Path.GetFullPath(Path.Combine(config.ConfigDir, file));
            }
        }

        return result;
    }

    public static RunProfile Overlay(RunProfile defaults, RunProfile overrides)
    {
        if (overrides == null)
        {
            return defaults;
        }

        Dictionary<string, string> Merge(Dictionary<string, string> a, Dictionary<string, string> b)
        {
            if (a == null && b == null)
            {
                return null;
            }

            var result = a == null ? new() : new Dictionary<string, string>(a);
            foreach (var pair in b ?? new())
            {
                result[pair.Key] = pair.Value;
            }

            return result;
        }
        return new RunProfile
        {
            Target = overrides.Target ?? defaults.Target,
            SchemaCollector = overrides.SchemaCollector ?? defaults.SchemaCollector,
            Pipeline = overrides.Pipeline ?? defaults.Pipeline,
            TimeZone = overrides.TimeZone ?? defaults.TimeZone,
            OutputTables = overrides.OutputTables ?? defaults.OutputTables,
            IncludeTags = overrides.IncludeTags ?? defaults.IncludeTags,
            ExcludeTags = overrides.ExcludeTags ?? defaults.ExcludeTags,
            Variants = Merge(defaults.Variants, overrides.Variants),
            Xargs = Merge(defaults.Xargs, overrides.Xargs),
            RequiredChecks = overrides.RequiredChecks ?? defaults.RequiredChecks,
            MaxDiagnostics = overrides.MaxDiagnostics ?? defaults.MaxDiagnostics,
            CodeTargets = overrides.CodeTargets ?? defaults.CodeTargets,
            DataTargets = overrides.DataTargets ?? defaults.DataTargets,
            OutputCodeDir = overrides.OutputCodeDir ?? defaults.OutputCodeDir,
            OutputDataDir = overrides.OutputDataDir ?? defaults.OutputDataDir,
        };
    }
}
