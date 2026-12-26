// Copyright 2026 Code Philosophy
//
// Permission is hereby granted, free of charge, to any person obtaining a copy
// of this software and associated documentation files (the "Software"), to deal
// in the Software without restriction, including without limitation the rights
// to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
// copies of the Software, and to permit persons to whom the Software is
// furnished to do so, subject to the following conditions:
//
// The above copyright notice and this permission notice shall be included in all
// copies or substantial portions of the Software.
//
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
// AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
// SOFTWARE.

using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using CommandLine;
using Luban.Diagnostics;
using Luban.Inspection;
using Luban.Pipeline;
using Luban.Schema;
using Luban.Tmpl;
using Luban.Validator;
using NLog;

namespace Luban.Agent;

internal static class Program
{
    private static readonly HashSet<string> s_modes = CommandCatalog
        .Commands.Select(c => c.Name)
        .ToHashSet(StringComparer.Ordinal);
    private static readonly JsonSerializerOptions s_input = new(DataInspection.JsonOptions)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    private class Options
    {
        [Option("mode")]
        public string Mode { get; set; }

        [Value(0, MetaName = "mode")]
        public string PositionalMode { get; set; }

        [Option("name")]
        public string Name { get; set; }

        [Option("conf")]
        public string ConfigFile { get; set; }

        [Option('t', "target")]
        public string Target { get; set; }

        [Option('s', "schemaCollector")]
        public string SchemaCollector { get; set; }

        [Option('p', "pipeline")]
        public string Pipeline { get; set; }

        [Option('o', "outputTable")]
        public IEnumerable<string> OutputTables { get; set; }

        [Option('i', "includeTag")]
        public IEnumerable<string> IncludeTags { get; set; }

        [Option('e', "excludeTag")]
        public IEnumerable<string> ExcludeTags { get; set; }

        [Option("variant")]
        public IEnumerable<string> Variants { get; set; }

        [Option("timeZone")]
        public string TimeZone { get; set; }

        [Option("customTemplateDir")]
        public IEnumerable<string> CustomTemplateDirs { get; set; }

        [Option("locale")]
        public string Locale { get; set; }

        [Option('l', "logConfig", Default = "nlog.xml")]
        public string LogConfig { get; set; }

        [Option("requireChecks")]
        public string RequiredChecks { get; set; }

        [Option("maxDiagnostics")]
        public int? MaxDiagnostics { get; set; }

        [Option('x', "xargs")]
        public IEnumerable<string> Xargs { get; set; }

        [Option("profile")]
        public string Profile { get; set; }

        [Option("optionsJson")]
        public string OptionsJson { get; set; }

        [Option("queryJson")]
        public string QueryJson { get; set; }

        [Option("referenceJson")]
        public string ReferenceJson { get; set; }

        [Option("table")]
        public string Table { get; set; }

        [Option("key")]
        public string Key { get; set; }

        [Option("recordIndex")]
        public int? RecordIndex { get; set; }

        [Option("field")]
        public IEnumerable<string> Fields { get; set; }

        [Option("offset")]
        public int? Offset { get; set; }

        [Option("limit")]
        public int? Limit { get; set; }

        [Option("baseline")]
        public string Baseline { get; set; }

        [Option("changesJson")]
        public string ChangesJson { get; set; }

        [Option("changesFile")]
        public string ChangesFile { get; set; }

        [Option("editOptionsJson")]
        public string EditOptionsJson { get; set; }

        [Option("dryRun")]
        public bool DryRun { get; set; }

        [Option("requestStdin")]
        public bool RequestStdin { get; set; }
    }

    private static void Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        Console.InputEncoding = Encoding.UTF8;
        string mode = null;
        MessageCatalog messages = null;
        try
        {
            if (args.Length == 0 || args.Contains("--help") || args.Contains("-h"))
            {
                var command = args.FirstOrDefault(a => s_modes.Contains(a));
                args = command == null ? ["help"] : ["help", "--name", command];
            }
            var opts = ParseArgs(args);
            if (opts.RequestStdin)
            {
                if (args.Length != 1)
                {
                    throw DataInspection.Usage("--requestStdin must be used alone");
                }

                var request = Read<InspectionRequest>(Console.In.ReadToEnd(), "request");
                CommandCatalog.ValidateRequest(request, s_input);
                opts = FromRequest(request);
            }
            mode = (opts.Mode ?? opts.PositionalMode)?.Trim().ToLowerInvariant();
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            LogManager.Setup().LoadConfigurationFromFile(opts.LogConfig);
            messages = new MessageCatalog(opts.Locale);
            if (mode == null || !s_modes.Contains(mode))
            {
                throw DataInspection.Usage($"Expected mode: {string.Join('|', s_modes.OrderBy(n => n))}");
            }

            if (mode == "capabilities")
            {
                Exit(AgentResult.Success(mode, Capabilities()));
                return;
            }
            ValidateModeOptions(opts, mode);
            if (mode is "help" or "request-schema" or "response-schema")
            {
                object result = mode switch
                {
                    "help" => CommandCatalog.Help(opts.Name, typeof(Options)),
                    "request-schema" => CommandCatalog.RequestSchema(opts.Name, s_input),
                    _ => CommandCatalog.ResponseSchema(DataInspection.JsonOptions),
                };
                Exit(AgentResult.Success(mode, result));
                return;
            }
            if (string.IsNullOrWhiteSpace(opts.ConfigFile))
            {
                throw DataInspection.Usage("--conf is required");
            }

            Run(opts, mode, messages);
        }
        catch (JsonException e)
        {
            Exit(AgentResult.Usage(e.Message));
        }
        catch (Exception e)
        {
            Exit(AgentResult.Fail(mode, e, messages));
        }
    }

    private static Options ParseArgs(string[] args)
    {
        var help = new StringWriter();
        var parser = new Parser(s =>
        {
            s.AllowMultiInstance = true;
            s.HelpWriter = help;
            s.IgnoreUnknownArguments = false;
        });
        var parsed = parser.ParseArguments<Options>(args);
        if (parsed.Tag != ParserResultType.Parsed)
        {
            throw DataInspection.Usage(help.ToString().Trim());
        }

        return ((Parsed<Options>)parsed).Value;
    }

    private static void ValidateModeOptions(Options opts, string mode)
    {
        bool dataQuery = mode is "query" or "locate";
        bool reference = mode == "references";
        if (!dataQuery && opts.QueryJson != null)
        {
            throw DataInspection.Usage("queryJson is only supported by query/locate");
        }

        if (!reference && opts.ReferenceJson != null)
        {
            throw DataInspection.Usage("referenceJson is only supported by references");
        }

        if (!dataQuery && !reference && (opts.Table != null || opts.Key != null || opts.Offset.HasValue))
        {
            throw DataInspection.Usage("table/key/offset are only supported by query/locate/references");
        }

        if (!dataQuery && (opts.RecordIndex.HasValue || opts.Fields?.Any() == true))
        {
            throw DataInspection.Usage("recordIndex/field are only supported by query/locate");
        }

        if (mode is not ("preview" or "edit") && (opts.ChangesJson != null || opts.ChangesFile != null))
        {
            throw DataInspection.Usage("changes are only supported by preview/edit");
        }

        if (mode != "edit" && (opts.EditOptionsJson != null || opts.DryRun))
        {
            throw DataInspection.Usage("edit options are only supported by edit");
        }

        if (mode != "diff" && opts.Baseline != null)
        {
            throw DataInspection.Usage("baseline is only supported by diff");
        }

        if (!dataQuery && !reference && mode is not ("diff" or "preview" or "edit") && opts.Limit.HasValue)
        {
            throw DataInspection.Usage("limit is only supported by query/locate/references/diff/preview/edit");
        }

        if (opts.Name != null && mode is not ("schema" or "list-tables" or "describe" or "help" or "request-schema"))
        {
            throw DataInspection.Usage("name is only supported by schema/list-tables/describe/help/request-schema");
        }
    }

    private static Options FromRequest(InspectionRequest request)
    {
        if (request.Edits != null && request.Changes != null)
        {
            throw DataInspection.Usage("Use either edits or changes, not both");
        }

        if (request.Edits != null && !string.Equals(request.Mode?.Trim(), "edit", StringComparison.OrdinalIgnoreCase))
        {
            throw DataInspection.Usage("edits is only supported by mode=edit");
        }

        return new()
        {
            Mode = request.Mode,
            ConfigFile = request.Conf,
            Profile = request.Profile,
            Name = request.Name,
            OptionsJson = JsonSerializer.Serialize(request.Options ?? new RunProfile(), DataInspection.JsonOptions),
            QueryJson =
                request.Query == null ? null : JsonSerializer.Serialize(request.Query, DataInspection.JsonOptions),
            ReferenceJson =
                request.Reference == null
                    ? null
                    : JsonSerializer.Serialize(request.Reference, DataInspection.JsonOptions),
            Baseline = request.Baseline,
            ChangesJson =
                request.Edits != null ? JsonSerializer.Serialize(request.Edits, DataInspection.JsonOptions)
                : request.Changes == null ? null
                : JsonSerializer.Serialize(request.Changes, DataInspection.JsonOptions),
            EditOptionsJson =
                request.EditOptions == null
                    ? null
                    : JsonSerializer.Serialize(request.EditOptions, DataInspection.JsonOptions),
            Limit = request.Limit,
            LogConfig = Path.Combine(AppContext.BaseDirectory, "nlog.xml"),
        };
    }

    private static T Read<T>(string json, string label)
    {
        try
        {
            return JsonSerializer.Deserialize<T>(json, s_input)
                ?? throw DataInspection.Usage($"{label} cannot be null");
        }
        catch (JsonException e)
        {
            throw DataInspection.Usage($"Invalid {label}: {e.Message}");
        }
    }

    private static object Capabilities() =>
        new
        {
            tool = "Luban.Agent",
            toolVersion = typeof(Program).Assembly.GetName().Version?.ToString(),
            commandCatalogVersion = CommandCatalog.Version,
            discovery = new
            {
                help = "help [--name <command>]",
                requestSchema = "request-schema [--name <command>]",
                responseSchema = "response-schema",
            },
            commands = CommandCatalog.Commands.Select(c => new
            {
                c.Name,
                c.Summary,
                c.WritesSource,
                requiresProject = c.RequiredFields.Contains("conf"),
            }),
            agentResultVersion = AgentResult.FormatVersion,
            schemaJsonVersion = SchemaJsonExporter.FormatVersion,
            validationReportVersion = 1,
            snapshotVersion = 1,
            semanticDiffVersion = 1,
            validationChecks = ValidationSession.BuiltinChecks,
            modes = s_modes.OrderBy(n => n).ToList(),
            fieldPathSyntax = "JSON Pointer (query/locate/diff/preview); diagnostic.fieldPath retains Luban field notation",
            filters = new[] { "eq", "ne", "lt", "le", "gt", "ge", "contains", "in" },
            previewOperations = new[] { "replace", "addRecord", "removeRecord" },
            recordEditing = new
            {
                formats = TextSourceFiles.WritableFormats,
                operations = new[] { "replace", "addRecord", "removeRecord" },
                binarySources = false,
                dryRun = true,
                sourceHashGuards = true,
                originalLoaderValidation = true,
            },
            structuredInput = "--requestStdin reads one InspectionRequest JSON object",
            limits = new
            {
                query = 1000,
                proposedChanges = 1000,
                diff = 10000,
            },
            companion = new { generate = "Luban.dll" },
            exitCodes = new
            {
                ok = 0,
                dataOrValidation = 1,
                schemaOrConfig = 2,
                usage = 3,
                @internal = 4,
            },
        };

    private static void Run(Options opts, string mode, MessageCatalog messages)
    {
        var config = new GlobalConfigLoader().Load(Path.GetFullPath(opts.ConfigFile));
        if (mode == "profiles")
        {
            Exit(
                AgentResult.Success(
                    mode,
                    config
                        .Profiles.OrderBy(p => p.Key, StringComparer.Ordinal)
                        .Select(p => new
                        {
                            name = p.Key,
                            p.Value.Target,
                            p.Value.CodeTargets,
                            p.Value.DataTargets,
                            p.Value.RequiredChecks,
                        })
                        .ToList()
                )
            );
            return;
        }
        var settings = RunProfileResolver.Overlay(
            RunProfileResolver.Resolve(config, opts.Profile),
            RunProfileResolver.FromJson(opts.OptionsJson)
        );
        var xargs = RunProfileResolver.Xargs(config, settings);
        foreach (var pair in KeyValues(opts.Xargs, "xargs"))
        {
            xargs[pair.Key] = pair.Value;
        }

        if (opts.RequiredChecks != null)
        {
            xargs["validation.requiredChecks"] = opts.RequiredChecks;
        }

        if (opts.MaxDiagnostics.HasValue)
        {
            xargs["validation.maxDiagnostics"] = opts.MaxDiagnostics.Value.ToString();
        }

        xargs["outputSaver"] = "null";
        var cli = new RunProfile
        {
            Target = opts.Target,
            SchemaCollector = opts.SchemaCollector,
            Pipeline = opts.Pipeline,
            TimeZone = opts.TimeZone,
            OutputTables = NonEmpty(opts.OutputTables),
            IncludeTags = NonEmpty(opts.IncludeTags),
            ExcludeTags = NonEmpty(opts.ExcludeTags),
            Variants = opts.Variants?.Any() == true ? KeyValues(opts.Variants, "variant") : null,
        };
        settings = RunProfileResolver.Overlay(settings, cli);
        if (string.IsNullOrWhiteSpace(settings.Target))
        {
            throw DataInspection.Usage("A target is required through --target, options or profile");
        }

        if (mode != "validate" && settings.Pipeline is not (null or "default"))
        {
            throw DataInspection.Usage("Inspection modes support the default pipeline only");
        }

        if (mode == "describe" && string.IsNullOrWhiteSpace(opts.Name))
        {
            throw DataInspection.Usage("--name is required for describe");
        }

        var arguments = new PipelineArguments
        {
            Profile = opts.Profile,
            Target = settings.Target,
            Config = config,
            SchemaCollector = settings.SchemaCollector ?? "default",
            ForceLoadTableDatas = true,
            CodeTargets = new(),
            DataTargets = new(),
            OutputTables = settings.OutputTables ?? new(),
            IncludeTags = settings.IncludeTags ?? new(),
            ExcludeTags = settings.ExcludeTags ?? new(),
            Variants = settings.Variants ?? new(),
            TimeZone = settings.TimeZone,
        };
        var scope = RunSession.Create(xargs, messages: messages);
        scope.Config = config;
        foreach (var dir in opts.CustomTemplateDirs ?? Array.Empty<string>())
        {
            scope.Templates.AddTemplateSearchPath(dir, true, true);
        }

        try
        {
            if (mode == "edit")
            {
                RecordEditor.Begin(arguments, scope.SourceFiles);
            }

            scope.Validation.Start(arguments);
            object result;
            if (mode == "validate")
            {
                scope.Pipeline = scope.Pipelines.CreatePipeline(settings.Pipeline ?? "default", scope);
                scope.Pipeline.Run(arguments);
                result = new { validated = scope.Validation.Report().Validation.ValidationPassed };
            }
            else
            {
                GenerationContext ctx;
                try
                {
                    ctx = SchemaCompilation.Compile(arguments, scope);
                    scope.Validation.SchemaReady(ctx);
                }
                catch
                {
                    scope.Validation.Stage("schema", "failed", "schema_compilation_failed");
                    throw;
                }
                var doc = SchemaJsonExporter.Build(ctx, true);
                if (mode is "schema" or "list-tables" or "describe")
                {
                    result = SchemaResult(doc, opts, mode);
                }
                else
                {
                    ctx.LoadDatas();
                    new DataValidatorContext(ctx).ValidateTables(ctx.Tables);
                    scope.Validation.Complete();
                    var snapshot = DataInspection.Capture(ctx, scope.Validation.Scope);
                    result = mode switch
                    {
                        "query" => DataInspection.Query(snapshot, Query(opts)),
                        "locate" => Locations(DataInspection.Query(snapshot, Query(opts))),
                        "snapshot" => snapshot,
                        "diff" => SemanticDiff.Compare(
                            SemanticDiff.ReadSnapshot(
                                opts.Baseline ?? throw DataInspection.Usage("--baseline is required")
                            ),
                            snapshot,
                            opts.Limit ?? 1000
                        ),
                        "references" => ReferenceInspection.Query(snapshot, References(opts)),
                        "preview" or "edit" => null,
                        _ => throw DataInspection.Usage("Unknown mode"),
                    };
                    if (mode is "preview" or "edit")
                    {
                        if (opts.ChangesFile != null && opts.ChangesJson != null)
                        {
                            throw DataInspection.Usage("Use either changesFile or changesJson");
                        }

                        var changeJson =
                            opts.ChangesFile != null
                                ? File.ReadAllText(opts.ChangesFile)
                                : opts.ChangesJson
                                    ?? throw DataInspection.Usage("--changesJson or --changesFile is required");
                        if (mode == "edit")
                        {
                            var edits = Read<List<RecordEdit>>(changeJson, "edits");
                            var editOptions =
                                opts.EditOptionsJson == null
                                    ? new RecordEditOptions()
                                    : Read<RecordEditOptions>(opts.EditOptionsJson, "edit options");
                            if (opts.DryRun)
                            {
                                editOptions.DryRun = true;
                            }

                            var edited = RecordEditor.Run(
                                scope,
                                ctx,
                                arguments,
                                snapshot,
                                edits,
                                editOptions,
                                opts.Limit ?? 1000
                            );
                            Finish(mode, edited.Result, edited.Report);
                            return;
                        }
                        var changes = Read<List<ProposedChange>>(changeJson, "changes");
                        var preview = ChangePreview.Run(
                            scope,
                            ctx,
                            arguments,
                            snapshot,
                            scope.Validation.Report().Validation,
                            changes,
                            opts.Limit ?? 1000
                        );
                        Finish(mode, preview.Result, preview.Report);
                        return;
                    }
                }
            }
            Finish(mode, result, scope.Validation.Report());
        }
        catch (Exception e)
        {
            var report = scope.Validation.Report(e);
            report.ExitCode = AgentExitCode.FromErrors(DiagnosticReport.FromException(e).Errors);
            Exit(AgentResult.FromReport(mode, report));
        }
    }

    private static void Finish(string mode, object value, DiagnosticReport report)
    {
        report.ExitCode =
            report.Ok ? 0
            : report.Errors.Any(e => e.Category == "cli") ? AgentExitCode.Usage
            : AgentExitCode.DataOrValidation;
        var result = AgentResult.FromReport(mode, report);
        result.Result = value;
        Exit(result);
    }

    private static object Locations(QueryPage page) =>
        new
        {
            page.Table,
            page.Total,
            page.Offset,
            page.Limit,
            page.HasMore,
            records = page
                .Records.Select(r => new
                {
                    r.Key,
                    r.RecordIndex,
                    r.Sources,
                })
                .ToList(),
        };

    private static DataQuery Query(Options opts)
    {
        var query = opts.QueryJson == null ? new DataQuery() : Read<DataQuery>(opts.QueryJson, "query");
        query.Table = opts.Table ?? query.Table;
        if (opts.Key != null)
        {
            query.Key = JsonNode.Parse(opts.Key);
        }

        query.RecordIndex = opts.RecordIndex ?? query.RecordIndex;
        if (opts.Fields?.Any() == true)
        {
            query.Fields = opts.Fields.ToList();
        }

        query.Offset = opts.Offset ?? query.Offset;
        query.Limit = opts.Limit ?? query.Limit;
        return query;
    }

    private static ReferenceQuery References(Options opts)
    {
        var query =
            opts.ReferenceJson == null
                ? new ReferenceQuery()
                : Read<ReferenceQuery>(opts.ReferenceJson, "reference query");
        query.Table = opts.Table ?? query.Table;
        if (opts.Key != null)
        {
            query.Key = JsonNode.Parse(opts.Key);
        }

        query.Offset = opts.Offset ?? query.Offset;
        query.Limit = opts.Limit ?? query.Limit;
        return query;
    }

    private static object SchemaResult(SchemaJsonDocument doc, Options opts, string mode)
    {
        bool Match(string name) => opts.Name == null || name.Contains(opts.Name, StringComparison.OrdinalIgnoreCase);
        if (mode == "schema")
        {
            return new SchemaJsonDocument
            {
                Version = doc.Version,
                Target = doc.Target,
                Manager = doc.Manager,
                TopModule = doc.TopModule,
                Groups = doc.Groups,
                IncludesNonExported = doc.IncludesNonExported,
                Tables = doc.Tables.Where(t => Match(t.FullName)).ToList(),
                Beans = doc.Beans.Where(b => Match(b.FullName)).ToList(),
                Enums = doc.Enums.Where(e => Match(e.FullName)).ToList(),
            };
        }

        if (mode == "list-tables")
        {
            return doc.Tables.Where(t => Match(t.FullName)).ToList();
        }

        var candidates = doc
            .Tables.Select(t =>
                (
                    t.FullName,
                    t.Name,
                    Value: (object)
                        new
                        {
                            kind = "table",
                            table = t,
                            valueType = doc.Beans.FirstOrDefault(b => b.FullName == t.ResolvedValueType),
                        }
                )
            )
            .Concat(doc.Beans.Select(b => (b.FullName, b.Name, Value: (object)new { kind = "bean", bean = b })))
            .Concat(doc.Enums.Select(e => (e.FullName, e.Name, Value: (object)new { kind = "enum", @enum = e })))
            .ToList();
        var exact = candidates.Where(c => c.FullName == opts.Name).ToList();
        if (exact.Count == 1)
        {
            return exact[0].Value;
        }

        var shortNames = candidates.Where(c => c.Name == opts.Name).ToList();
        var matches = shortNames.Count > 0 ? shortNames : candidates.Where(c => Match(c.FullName)).ToList();
        if (matches.Count != 1)
        {
            throw DataInspection.Usage($"Name '{opts.Name}' is missing or ambiguous; use an exact full name");
        }

        return matches[0].Value;
    }

    private static List<string> NonEmpty(IEnumerable<string> values) => values?.Any() == true ? values.ToList() : null;

    private static Dictionary<string, string> KeyValues(IEnumerable<string> values, string label)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var value in values ?? Array.Empty<string>())
        {
            var pair = value.Split('=', 2);
            if (pair.Length != 2 || string.IsNullOrWhiteSpace(pair[0]) || !map.TryAdd(pair[0], pair[1]))
            {
                throw DataInspection.Usage($"Invalid or duplicate {label} '{value}'");
            }
        }
        return map;
    }

    private static void Exit(AgentResult result)
    {
        Console.Out.WriteLine(result.ToJson());
        Environment.Exit(result.ExitCode);
    }
}
