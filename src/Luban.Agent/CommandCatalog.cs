using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Schema;
using System.Text.Json.Serialization.Metadata;
using CommandLine;
using Luban.Diagnostics;
using Luban.Inspection;

namespace Luban.Agent;

internal sealed record CommandDescription(
    string Name,
    string Summary,
    string[] RequestFields,
    string[] RequiredFields,
    string[] CliOptions,
    string ResultShape,
    JsonObject Example,
    bool WritesSource = false
);

/// <summary>The shared command registry drives discovery, request schemas and dispatch validation.</summary>
internal static class CommandCatalog
{
    public const int Version = 1;
    private static readonly IReadOnlyDictionary<string, string> s_optionHelp = new Dictionary<string, string>
    {
        ["mode"] = "Command name; can also be the first positional argument.",
        ["conf"] = "Path to luban.conf, relative to the working directory.",
        ["profile"] = "Named profile from luban.conf; explicit options override it.",
        ["name"] = "Schema name filter, table/type name for describe, or command name for discovery.",
        ["optionsJson"] = "RunProfile JSON object, including target, variants, xargs and requiredChecks.",
        ["target"] = "Configured target; defaults to all when no profile target is selected.",
        ["schemaCollector"] = "Schema collector name; defaults to default.",
        ["pipeline"] = "Pipeline name; defaults to default.",
        ["outputTable"] = "Table selection (multiple values).",
        ["includeTag"] = "Included record tags (multiple values).",
        ["excludeTag"] = "Excluded record tags (multiple values).",
        ["variant"] = "Variant selections, in table=variant form (multiple values).",
        ["timeZone"] = "Time zone used when parsing date/time values.",
        ["customTemplateDir"] = "Additional template directories (multiple values).",
        ["locale"] = "Diagnostic message locale.",
        ["logConfig"] = "Logging configuration file; logs must remain on stderr.",
        ["requireChecks"] = "Comma-separated validation checks that must execute.",
        ["maxDiagnostics"] = "Maximum retained diagnostics; must be positive.",
        ["xargs"] = "Additional key=value settings (multiple values).",
        ["queryJson"] = "DataQuery JSON object; --table, --key and other explicit query flags override it.",
        ["referenceJson"] = "ReferenceQuery JSON object; explicit reference flags override it.",
        ["table"] = "Resolved table name, required for query/locate/references unless supplied in JSON.",
        ["key"] = "Record key encoded as JSON: number, quoted string, or composite-key object.",
        ["recordIndex"] = "Nonnegative parsed record index for tables without a usable key.",
        ["field"] = "Projected field paths using JSON Pointer (multiple values).",
        ["offset"] = "Nonnegative pagination offset; defaults to 0.",
        ["limit"] =
            "Page/change limit: query/locate/references 1..1000 (default 100); diff/preview/edit 1..10000 (default 1000).",
        ["baseline"] = "Snapshot JSON file path; accepts raw snapshot or successful snapshot AgentResult.",
        ["changesJson"] = "JSON array of proposed changes or record edits; alternative to changesFile.",
        ["changesFile"] = "UTF-8 JSON file containing proposed changes or record edits.",
        ["editOptionsJson"] = "RecordEditOptions JSON object: dryRun and expectedFileHashes.",
        ["dryRun"] = "Validate and preview record edits without saving source files.",
    };
    private static readonly string[] s_commonFields = ["mode", "conf", "profile", "options"];
    private static readonly string[] s_commonOptions =
    [
        "mode",
        "conf",
        "profile",
        "optionsJson",
        "target",
        "schemaCollector",
        "pipeline",
        "outputTable",
        "includeTag",
        "excludeTag",
        "variant",
        "timeZone",
        "customTemplateDir",
        "locale",
        "logConfig",
        "requireChecks",
        "maxDiagnostics",
        "xargs",
    ];

    public static readonly IReadOnlyList<CommandDescription> Commands =
    [
        Info("capabilities", "Discover versions, commands, limits and exit codes.", "Capability manifest"),
        Info("help", "List commands and CLI options; use --name for one command.", "Command documentation", true),
        Info(
            "request-schema",
            "Export JSON Schema for stdin requests; use --name for one command.",
            "JSON Schema (draft 2020-12)",
            true
        ),
        Info(
            "response-schema",
            "Export the shared AgentResult output envelope JSON Schema.",
            "JSON Schema (draft 2020-12)"
        ),
        Operational(
            "profiles",
            "List named execution profiles without loading schema or data.",
            [],
            [],
            [],
            "Profile summaries"
        ),
        Operational(
            "validate",
            "Load and validate configuration data; inspect validation evidence.",
            [],
            [],
            [],
            "{ validated: boolean }"
        ),
        Operational(
            "schema",
            "Inspect the resolved schema, optionally filtered by name.",
            ["name"],
            [],
            ["name"],
            "SchemaJsonDocument"
        ),
        Operational(
            "list-tables",
            "List resolved tables, optionally filtered by name.",
            ["name"],
            [],
            ["name"],
            "Table summaries[]"
        ),
        Operational(
            "describe",
            "Describe one table or type by name.",
            ["name"],
            ["name"],
            ["name"],
            "Table or type description",
            new() { ["name"] = "TbItem" }
        ),
        Operational(
            "query",
            "Read parsed records using keys, filters, projections and pagination.",
            ["query", "limit"],
            ["query"],
            ["queryJson", "table", "key", "recordIndex", "field", "offset", "limit"],
            "QueryPage",
            new()
            {
                ["query"] = new JsonObject { ["table"] = "TbItem", ["key"] = 1001 },
            }
        ),
        Operational(
            "locate",
            "Locate record and field sources without returning record values.",
            ["query", "limit"],
            ["query"],
            ["queryJson", "table", "key", "recordIndex", "field", "offset", "limit"],
            "Source page",
            new()
            {
                ["query"] = new JsonObject
                {
                    ["table"] = "TbItem",
                    ["key"] = 1001,
                    ["fields"] = new JsonArray("/name"),
                },
            }
        ),
        Operational(
            "snapshot",
            "Capture parsed data, schema, source locations and references.",
            [],
            [],
            [],
            "InspectionSnapshot"
        ),
        Operational(
            "diff",
            "Compare current parsed data with a snapshot file.",
            ["baseline", "limit"],
            ["baseline"],
            ["baseline", "limit"],
            "SemanticDiffResult",
            new() { ["baseline"] = "baseline.json" }
        ),
        Operational(
            "references",
            "Find declared references to a table or record.",
            ["reference", "limit"],
            ["reference"],
            ["referenceJson", "table", "key", "offset", "limit"],
            "Reference page",
            new()
            {
                ["reference"] = new JsonObject { ["table"] = "TbItem", ["key"] = 1001 },
            }
        ),
        Operational(
            "preview",
            "Validate proposed changes and report direct reference impacts without saving.",
            ["changes", "limit"],
            ["changes"],
            ["changesJson", "changesFile", "limit"],
            "PreviewResult",
            new() { ["changes"] = Changes() }
        ),
        Operational(
            "edit",
            "Validate and save JSON/YAML/XML/CSV/TSV record edits; dryRun prevents writes.",
            ["edits", "changes", "editOptions", "limit"],
            [],
            ["changesJson", "changesFile", "editOptionsJson", "dryRun", "limit"],
            "RecordEditResult",
            new()
            {
                ["edits"] = Changes(),
                ["editOptions"] = new JsonObject { ["dryRun"] = true },
            },
            true
        ),
    ];

    public static CommandDescription Find(string name) =>
        Commands.FirstOrDefault(c => c.Name == name) ?? throw DataInspection.Usage($"Unknown command '{name}'");

    private static JsonArray Changes() =>
        new(
            new JsonObject
            {
                ["table"] = "TbItem",
                ["key"] = 1001,
                ["path"] = "/name",
                ["value"] = "New name",
            }
        );

    private static CommandDescription Info(string name, string summary, string result, bool acceptsName = false) =>
        new(
            name,
            summary,
            acceptsName ? ["mode", "name"] : ["mode"],
            ["mode"],
            acceptsName ? ["mode", "name"] : ["mode"],
            result,
            new() { ["mode"] = name }
        );

    private static CommandDescription Operational(
        string name,
        string summary,
        string[] fields,
        string[] required,
        string[] options,
        string result,
        JsonObject example = null,
        bool writes = false
    )
    {
        var request = new JsonObject { ["mode"] = name, ["conf"] = "luban.conf" };
        foreach (var pair in example ?? new JsonObject())
        {
            request[pair.Key] = pair.Value?.DeepClone();
        }
        return new(
            name,
            summary,
            [.. s_commonFields, .. fields],
            ["mode", "conf", .. required],
            [.. s_commonOptions, .. options],
            result,
            request,
            writes
        );
    }

    public static object Help(string name, Type optionsType)
    {
        var selected = name == null ? Commands : [Find(name)];
        return new
        {
            version = Version,
            usage = "dotnet Luban.Agent.dll <command> [options] | dotnet Luban.Agent.dll --requestStdin",
            discovery = new[]
            {
                "help",
                "help --name query",
                "request-schema --name edit",
                "response-schema",
                "capabilities",
            },
            commands = selected.Select(c => new
            {
                c.Name,
                c.Summary,
                c.ResultShape,
                requiredRequestFields = c.RequiredFields,
                requiresProject = c.RequiredFields.Contains("conf"),
                c.WritesSource,
                dryRunOption = c.WritesSource ? "--dryRun / editOptions.dryRun" : null,
                options = optionsType
                    .GetProperties()
                    .Select(p => new { Property = p, Option = p.GetCustomAttribute<OptionAttribute>() })
                    .Where(p => p.Option != null && c.CliOptions.Contains(p.Option.LongName))
                    .Select(p => new
                    {
                        flag = "--" + p.Option.LongName,
                        shortFlag = string.IsNullOrEmpty(p.Option.ShortName) ? null : "-" + p.Option.ShortName,
                        type = OptionType(p.Property.PropertyType),
                        description = s_optionHelp[p.Option.LongName],
                        defaultValue = p.Option.Default,
                    }),
                requestSchemaCommand = $"request-schema --name {c.Name}",
                stdinExample = c.Example,
            }),
            transport = new
            {
                input = "One JSON object via --requestStdin, or CLI arguments; stdin cannot be combined with other flags.",
                output = "Exactly one AgentResult JSON object on stdout; logs on stderr; process exit code equals exitCode.",
                paths = "conf and baseline use the working directory; profile paths use the configuration directory; edit sourceFile uses dataDir.",
                precedence = "Explicit CLI arguments override optionsJson, then named profile, then defaults; dictionaries merge by key.",
                generation = "Use Luban.dll --conf luban.conf --profile <profile> --strict --errorFormat json for code/data generation.",
            },
        };
    }

    private static string OptionType(Type type) =>
        type == typeof(bool) ? "boolean"
        : (Nullable.GetUnderlyingType(type) ?? type) == typeof(int) ? "integer"
        : type == typeof(string) ? "string"
        : "string[]";

    private static JsonNode Export(Type type, JsonSerializerOptions input)
    {
        var options = new JsonSerializerOptions(input) { TypeInfoResolver = new DefaultJsonTypeInfoResolver() };
        return options.GetJsonSchemaAsNode(type);
    }

    public static JsonNode RequestSchema(string name, JsonSerializerOptions input)
    {
        if (name == null)
        {
            return new JsonObject
            {
                ["$schema"] = "https://json-schema.org/draft/2020-12/schema",
                ["title"] = "Luban.Agent requests",
                ["oneOf"] = new JsonArray(Commands.Select(c => RequestSchema(c.Name, input)).ToArray()),
            };
        }
        var command = Find(name);
        var schema = Export(typeof(InspectionRequest), input).AsObject();
        schema["$schema"] = "https://json-schema.org/draft/2020-12/schema";
        schema["title"] = $"Luban.Agent {name} request";
        schema["description"] = command.Summary;
        schema["type"] = "object";
        var properties = schema["properties"].AsObject();
        foreach (var key in properties.Select(p => p.Key).Except(command.RequestFields).ToList())
        {
            properties.Remove(key);
        }
        properties["mode"] = new JsonObject { ["const"] = name };
        if (properties["conf"] is JsonObject conf)
        {
            conf["minLength"] = 1;
        }
        schema["required"] = new JsonArray(command.RequiredFields.Select(f => JsonValue.Create(f)).ToArray());
        foreach (var field in command.RequiredFields.Where(f => f != "mode"))
        {
            if (properties[field] is JsonObject property && property["type"] is JsonArray types)
            {
                property["type"] = types.First(t => t.GetValue<string>() != "null").DeepClone();
            }
        }
        if (name == "edit")
        {
            schema["oneOf"] = new JsonArray(
                new JsonObject { ["required"] = new JsonArray("edits") },
                new JsonObject { ["required"] = new JsonArray("changes") }
            );
        }
        foreach (var field in new[] { "changes", "edits" }.Where(properties.ContainsKey))
        {
            var array = properties[field].AsObject();
            array["type"] = "array";
            array["minItems"] = 1;
            array["maxItems"] = 1000;
            var item = array["items"].AsObject();
            item["type"] = "object";
            item["required"] = new JsonArray("table");
            item["properties"]["table"]["type"] = "string";
            item["properties"]["table"]["minLength"] = 1;
            item["properties"]["op"] = new JsonObject
            {
                ["enum"] = new JsonArray("replace", "addRecord", "removeRecord"),
                ["default"] = "replace",
            };
        }
        foreach (var field in new[] { "query", "reference" }.Where(properties.ContainsKey))
        {
            var query = properties[field].AsObject();
            query["required"] = new JsonArray("table");
            query["properties"]["table"]["type"] = "string";
            query["properties"]["table"]["minLength"] = 1;
            query["properties"]["offset"]["minimum"] = 0;
            query["properties"]["offset"]["default"] = 0;
            Range(query["properties"]["limit"], 1000, 100);
            if (field == "query")
            {
                query["properties"]["recordIndex"]["minimum"] = 0;
                query["properties"]["fields"]["description"] = "JSON Pointer paths, e.g. /name or /rewards/0/id.";
                var filter = query["properties"]["filters"]["items"];
                filter["type"] = "object";
                filter["required"] = new JsonArray("path");
                filter["properties"]["op"] = new JsonObject
                {
                    ["enum"] = new JsonArray("eq", "ne", "lt", "le", "gt", "ge", "contains", "in"),
                    ["default"] = "eq",
                };
            }
        }
        if (properties["limit"] != null)
        {
            bool query = name is "query" or "locate" or "references";
            Range(properties["limit"], query ? 1000 : 10000, query ? 100 : 1000);
        }
        if (properties["options"] is JsonObject settings)
        {
            settings["properties"]["maxDiagnostics"]["minimum"] = 1;
        }
        schema["examples"] = new JsonArray(command.Example.DeepClone());
        return schema;
    }

    private static void Range(JsonNode node, int maximum, int defaultValue)
    {
        node["minimum"] = 1;
        node["maximum"] = maximum;
        node["default"] = defaultValue;
    }

    public static JsonNode ResponseSchema(JsonSerializerOptions options)
    {
        var schema = Export(typeof(AgentResult), options);
        schema["$schema"] = "https://json-schema.org/draft/2020-12/schema";
        schema["title"] = "AgentResult envelope; result varies by command (see help.resultShape)";
        schema["type"] = "object";
        schema["required"] = new JsonArray("version", "ok", "exitCode", "errors");
        schema["properties"]["version"] = new JsonObject { ["const"] = AgentResult.FormatVersion };
        schema["properties"]["exitCode"] = new JsonObject { ["enum"] = new JsonArray(0, 1, 2, 3, 4) };
        return schema;
    }

    public static void ValidateRequest(InspectionRequest request, JsonSerializerOptions options)
    {
        var command = Find(request.Mode?.Trim().ToLowerInvariant());
        var fields = JsonSerializer.SerializeToNode(request, options).AsObject();
        foreach (var pair in fields.Where(p => p.Value != null))
        {
            if (!command.RequestFields.Contains(pair.Key))
            {
                throw DataInspection.Usage(
                    $"'{pair.Key}' is not supported by {command.Name}; use request-schema --name {command.Name}"
                );
            }
        }
    }
}
