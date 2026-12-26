using System.Reflection;
using Luban.Datas;
using Luban.Defs;
using Luban.Pipeline;
using Luban.Types;
using Luban.Validator;

namespace Luban.Diagnostics;

public sealed class DiagnosticSource
{
    internal DiagnosticSource Snapshot() => (DiagnosticSource)MemberwiseClone();

    public string File { get; set; }
    public string Sheet { get; set; }
    public string Cell { get; set; }
    public string Path { get; set; }
    public bool Proposed { get; set; }
    public string Precision =>
        Cell != null ? "cell"
        : Path != null ? "path"
        : Sheet != null ? "sheet"
        : File != null ? "file"
        : "proposed";
}

public sealed class ValidationCheck
{
    public string Name { get; set; }
    public string Status { get; set; } = "notApplicable";
    public string Reason { get; set; }
    public long Executed { get; set; }
    public long Skipped { get; set; }
    public long Failures { get; set; }
    public string Unit { get; set; } = "ruleInvocations";
}

public sealed class ValidationScope
{
    internal ValidationScope Snapshot()
    {
        var copy = (ValidationScope)MemberwiseClone();
        copy.Groups = Groups.ToList();
        copy.RequestedTables = RequestedTables.ToList();
        copy.LoadedTables = LoadedTables.OrderBy(name => name, StringComparer.Ordinal).ToList();
        copy.ExportedTables = ExportedTables.ToList();
        copy.Variants = new(Variants, Variants.Comparer);
        copy.IncludeTags = IncludeTags.ToList();
        copy.ExcludeTags = ExcludeTags.ToList();
        return copy;
    }

    public string Config { get; set; }
    public string ToolVersion { get; set; }
    public string Target { get; set; }
    public string Profile { get; set; }
    public string SchemaCollector { get; set; }
    public List<string> Groups { get; set; } = new();
    public List<string> RequestedTables { get; set; } = new();
    public List<string> LoadedTables { get; set; } = new();
    public List<string> ExportedTables { get; set; } = new();
    public Dictionary<string, string> Variants { get; set; } = new();
    public List<string> IncludeTags { get; set; } = new();
    public List<string> ExcludeTags { get; set; } = new();
    public string TimeZone { get; set; }
    public string RecordPolicy { get; set; } =
        "tagFilteredRecordsExceptUnchecked; ignored rows are excluded by loaders";
    public long LoadedRecords { get; set; }
    public long FilteredRecords { get; set; }
    public long ValidatedRecords { get; set; }
    public long UncheckedRecords { get; set; }
    public string PathRoot { get; set; }
    public string TextProvider { get; set; }
    public string TextFile { get; set; }
    public string TextKeyField { get; set; }
    public string LanguageField { get; set; }
}

public sealed class ValidationReport
{
    public int Version { get; set; } = 1;
    public bool Completed { get; set; }
    public bool ValidationPassed { get; set; }
    public bool RequirementsSatisfied { get; set; }
    public List<string> RequiredChecks { get; set; } = new();
    public List<string> RequiredChecksMissing { get; set; } = new();
    public List<ValidationCheck> Checks { get; set; } = new();
    public ValidationScope Scope { get; set; }
    public int MaxDiagnostics { get; set; }
    public long TotalDiagnostics { get; set; }
    public long OmittedDiagnostics { get; set; }
    public bool Truncated => OmittedDiagnostics > 0;
}

/// <summary>Per-run, thread-safe validation evidence. Does not parse log messages.</summary>
public sealed class ValidationSession
{
    private readonly EnvManager _env;
    private bool _hasTextProvider;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> _warnings = new();

    public MessageCatalog Messages { get; }

    public ValidationSession(EnvManager env, MessageCatalog messages = null)
    {
        _env = env ?? throw new ArgumentNullException(nameof(env));
        Messages = messages ?? MessageCatalog.English;
    }

    public bool FirstWarning(string key) => _warnings.TryAdd(key, 0);

    public static readonly string[] BuiltinChecks =
    {
        "schema",
        "type",
        "index",
        "ref",
        "range",
        "size",
        "set",
        "regex",
        "not-default",
        "path",
        "text",
    };
    private readonly object _gate = new();
    private readonly Dictionary<string, ValidationCheck> _checks = BuiltinChecks.ToDictionary(
        n => n,
        n => new ValidationCheck
        {
            Name = n,
            Unit = n switch
            {
                "schema" => "compilations",
                "type" => "tablesParsed",
                "index" => "tableIndexesAndCollectionInvocations",
                _ => "ruleInvocations",
            },
        }
    );
    private readonly List<DiagnosticItem> _diagnostics = new();
    private readonly HashSet<string> _declared = new(StringComparer.Ordinal);
    private List<string> _required = new();
    private int _limit = 1000;
    private long _total;
    private bool _started,
        _completed,
        _requirementsChecked;
    public ValidationScope Scope { get; } = new();

    public void Start(PipelineArguments args)
    {
        if (_started)
        {
            return;
        }

        _started = true;
        Scope.Config = Path.GetFullPath(Path.Combine(args.Config.ConfigDir, args.Config.ConfigFileName));
        Scope.ToolVersion = typeof(ValidationSession)
            .Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion;
        var entry = Assembly.GetEntryAssembly();
        if (entry?.GetName().Name is "Luban" or "Luban.Agent")
        {
            Scope.ToolVersion = entry.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                ?? Scope.ToolVersion;
        }

        Scope.Target = args.Target;
        Scope.Profile = args.Profile;
        Scope.SchemaCollector = args.SchemaCollector;
        Scope.RequestedTables = args.OutputTables?.ToList() ?? new();
        Scope.IncludeTags = args.IncludeTags?.ToList() ?? new();
        Scope.ExcludeTags = args.ExcludeTags?.ToList() ?? new();
        Scope.Variants = args.Variants == null ? new() : new(args.Variants);
        var env = _env;
        Scope.PathRoot = env.GetOptionRaw("pathValidator.rootDir");
        Scope.TextProvider = env.GetOptionRaw("l10n.provider");
        Scope.TextFile = env.GetOptionRaw("l10n.textFile.path");
        Scope.TextKeyField = env.GetOptionRaw("l10n.textFile.keyFieldName");
        Scope.LanguageField = env.GetOptionRaw("l10n.textFile.languageFieldName");
        var limit = env.GetOptionRaw("validation.maxDiagnostics");
        if (limit != null)
        {
            if (!int.TryParse(limit, out var parsedLimit) || parsedLimit < 1)
            {
                throw new LubanException("error.cli.usage", "validation.maxDiagnostics must be a positive integer")
                {
                    Diagnostic = new DiagnosticItem
                    {
                        Category = "cli",
                        Code = "error.cli.usage",
                        Message = "validation.maxDiagnostics must be a positive integer",
                    },
                };
            }

            _limit = parsedLimit;
        }
        _required = (env.GetOptionRaw("validation.requiredChecks") ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToList();
        Stage("schema", "blocked", "schema_not_completed");
        Stage("type", "blocked", "data_not_loaded");
        Stage("index", "blocked", "data_not_loaded");
    }

    public void SchemaReady(GenerationContext ctx)
    {
        _hasTextProvider = ctx.TextProvider != null;
        Stage("schema", "passed");
        Scope.Groups = ctx.Target.Groups?.ToList() ?? new();
        Scope.TimeZone = ctx.TimeZone.Id;
        Scope.ExportedTables = ctx
            .ExportTables.Select(t => t.FullName)
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToList();
        var visited = new HashSet<DefBean>();
        void Walk(TType type)
        {
            foreach (var validator in type.Validators)
            {
                var name = RuleName(validator);
                _declared.Add(name);
                Check(name);
            }
            if (type is TBean bean && visited.Add(bean.DefBean))
            {
                foreach (var field in bean.DefBean.HierarchyFields)
                {
                    Walk(field.CType);
                }

                if (bean.DefBean.Children != null)
                {
                    foreach (var child in bean.DefBean.Children)
                    {
                        Walk(TBean.Create(false, child, null));
                    }
                }
            }
            else if (type is TMap map)
            {
                Walk(map.KeyType);
                Walk(map.ValueType);
            }
            else if (type.ElementType != null)
            {
                Walk(type.ElementType);
            }
        }
        foreach (var table in ctx.Tables)
        {
            Walk(table.ValueTType);
        }

        foreach (var name in _declared)
        {
            Stage(name, "blocked", "validation_not_run");
        }
    }

    public void Stage(string name, string status, string reason = null)
    {
        lock (_gate)
        {
            var check = Check(name);
            if (status == "passed" && check.Status is "failed" or "error")
            {
                return;
            }

            check.Status = status;
            check.Reason = reason;
            if (status == "passed")
            {
                check.Executed++;
            }
        }
    }

    private ValidationCheck Check(string name)
    {
        if (!_checks.TryGetValue(name, out var check))
        {
            _checks[name] = check = new ValidationCheck { Name = name };
        }

        return check;
    }

    public static string RuleName(IDataValidator validator) =>
        validator.GetType().GetCustomAttribute<ValidatorAttribute>()?.Name ?? validator.GetType().FullName;

    public void RecordLoaded(DefTable table, int count)
    {
        lock (_gate)
        {
            Scope.LoadedTables.Add(table.FullName);
            Scope.LoadedRecords += count;
        }
    }

    public void RecordValidated(bool uncheckedRecord)
    {
        lock (_gate)
        {
            if (uncheckedRecord)
            {
                Scope.UncheckedRecords++;
            }
            else
            {
                Scope.ValidatedRecords++;
            }
        }
    }

    public void RecordFiltered(int count)
    {
        lock (_gate)
        {
            Scope.FilteredRecords += count;
        }
    }

    public void RunRule(
        IDataValidator validator,
        TType type,
        DType value,
        DataValidatorContext context,
        bool uncheckedRecord
    )
    {
        var name = RuleName(validator);
        string reason =
            uncheckedRecord ? "record_unchecked"
            : name == "path" && string.IsNullOrWhiteSpace(Scope.PathRoot) ? "missing_path_root"
            : name == "text" && !_hasTextProvider ? "missing_text_provider"
            : null;
        if (reason != null)
        {
            lock (_gate)
            {
                var c = Check(name);
                c.Skipped++;
                c.Reason = reason;
            }
            return;
        }
        if (value == null)
        {
            return; // Null values are not applicable, matching existing validator semantics.
        }

        lock (_gate)
        {
            Check(name).Executed++;
        }
        try
        {
            validator.Validate(context, type, value);
        }
        catch (Exception e)
        {
            var diagnostic = context.CreateDiagnostic(
                validator,
                value,
                "error.validation.validator_exception",
                e.Message
            );
            diagnostic.Expected = new { constraint = validator.Args, exceptionType = e.GetType().FullName };
            Add(diagnostic);
            lock (_gate)
            {
                Check(name).Status = "error";
            }
        }
    }

    public void Add(DiagnosticItem item)
    {
        lock (_gate)
        {
            _total++;
            if (item.Rule != null)
            {
                var check = Check(item.Rule);
                check.Failures++;
                if (check.Status != "error")
                {
                    check.Status = "failed";
                }
            }
            _diagnostics.Add(item.Snapshot());
            // Keep the same first N diagnostics under deterministic ordering, regardless of thread scheduling.
            _diagnostics.Sort(CompareDiagnostics);
            if (_diagnostics.Count > _limit)
            {
                _diagnostics.RemoveAt(_diagnostics.Count - 1);
            }
        }
    }

    private static int CompareDiagnostics(DiagnosticItem a, DiagnosticItem b) =>
        StringComparer.Ordinal.Compare(
            $"{a.Table}\0{System.Text.Json.JsonSerializer.Serialize(a.RecordKey)}\0{a.RecordIndex:D10}\0{a.FieldPath}\0{a.Code}\0{a.File}\0{a.Location}\0{a.Message}",
            $"{b.Table}\0{System.Text.Json.JsonSerializer.Serialize(b.RecordKey)}\0{b.RecordIndex:D10}\0{b.FieldPath}\0{b.Code}\0{b.File}\0{b.Location}\0{b.Message}"
        );

    public void Complete()
    {
        lock (_gate)
        {
            _completed = true;
            foreach (var name in _declared)
            {
                var c = Check(name);
                if (c.Status == "error")
                {
                    continue;
                }

                c.Status =
                    c.Failures > 0 ? "failed"
                    : c.Skipped > 0 ? "skipped"
                    : c.Executed > 0 ? "passed"
                    : "notApplicable";
                if (c.Skipped == 0)
                {
                    c.Reason = c.Executed == 0 ? "no_applicable_values" : null;
                }
            }
        }
        CheckRequirements();
    }

    public bool HasFailures
    {
        get
        {
            lock (_gate)
            {
                return _total > 0;
            }
        }
    }
    public bool RequirementsFailed => MissingRequirements().Count > 0;

    private List<string> MissingRequirements() =>
        _required.Where(n => !_checks.TryGetValue(n, out var c) || c.Status != "passed").ToList();

    public void CheckRequirements()
    {
        lock (_gate)
        {
            if (_requirementsChecked)
            {
                return;
            }

            _requirementsChecked = true;
            foreach (var name in MissingRequirements())
            {
                Add(
                    new DiagnosticItem
                    {
                        Category = "validation",
                        Code = "error.validation.required_check_missing",
                        Message = $"Required check '{name}' did not complete with status passed.",
                        Expected = new { check = name, status = "passed" },
                    }
                );
            }
        }
    }

    public DiagnosticReport Report(Exception exception = null, int exitCode = 0)
    {
        lock (_gate)
        {
            if (exception != null)
            {
                foreach (var item in DiagnosticReport.FromException(exception, messages: Messages).Errors)
                {
                    Add(item);
                }
            }

            if (exception != null)
            {
                _completed = false;
            }

            CheckRequirements();
            var report = new DiagnosticReport
            {
                Ok = !HasFailures && !RequirementsFailed,
                ExitCode = exitCode,
                Errors = _diagnostics.Select(item => item.Snapshot()).ToList(),
            };
            report.Validation = new ValidationReport
            {
                Completed = _completed,
                ValidationPassed =
                    _completed
                    && _total == 0
                    && _checks.Values.All(c => c.Status is not ("failed" or "error" or "blocked")),
                RequirementsSatisfied = !RequirementsFailed,
                RequiredChecks = _required.ToList(),
                RequiredChecksMissing = MissingRequirements(),
                Checks = _checks
                    .Values.OrderBy(c => c.Name, StringComparer.Ordinal)
                    .Select(c => new ValidationCheck
                    {
                        Name = c.Name,
                        Status = c.Status,
                        Reason = c.Reason,
                        Executed = c.Executed,
                        Skipped = c.Skipped,
                        Failures = c.Failures,
                        Unit = c.Unit,
                    })
                    .ToList(),
                Scope = Scope.Snapshot(),
                MaxDiagnostics = _limit,
                TotalDiagnostics = _total,
                OmittedDiagnostics = _total - _diagnostics.Count,
            };
            return report;
        }
    }

    public static object Value(DType data) =>
        data switch
        {
            null => null,
            DBool x => x.Value,
            DByte x => x.Value,
            DShort x => x.Value,
            DInt x => x.Value,
            DLong x => x.Value,
            DFloat x when float.IsFinite(x.Value) => x.Value,
            DDouble x when double.IsFinite(x.Value) => x.Value,
            DString x => x.Value,
            DEnum x => x.Value,
            DDateTime x => x.ToFormatString(),
            _ => data.ToString(),
        };
}
