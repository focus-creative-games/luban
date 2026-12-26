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

using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Luban.Inspection;
using Luban.Schema;
using ModelContextProtocol.Server;

namespace Luban.Mcp;

[McpServerToolType]
public static class LubanTools
{
    private static readonly JsonSerializerOptions s_json = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    [McpServerTool, Description("List Luban tables via Luban.Agent. Prefers LUBAN_AGENT_DLL.")]
    public static async Task<string> ListTables(
        [Description("Absolute path to luban.conf")] string conf,
        [Description("Export target; defaults to the selected profile, otherwise all")] string? target = null,
        [Description("Optional path to Luban.Agent.dll")] string? agentDll = null,
        RunProfile? options = null,
        string? profile = null,
        CancellationToken cancellationToken = default
    )
    {
        return await RunInspectionAsync(
            new()
            {
                Mode = "list-tables",
                Conf = conf,
                Profile = profile,
                Options = Options(target, options, profile),
            },
            agentDll,
            cancellationToken
        );
    }

    [McpServerTool, Description("Get compiled Luban schema JSON via Luban.Agent (optional name filter).")]
    public static async Task<string> GetSchema(
        [Description("Absolute path to luban.conf")] string conf,
        [Description("Export target; defaults to profile or all")] string? target = null,
        [Description("Optional filter: fullName contains this string")] string? nameFilter = null,
        [Description("Optional path to Luban.Agent.dll")] string? agentDll = null,
        RunProfile? options = null,
        string? profile = null,
        CancellationToken cancellationToken = default
    )
    {
        return await RunInspectionAsync(
            new()
            {
                Mode = "schema",
                Conf = conf,
                Profile = profile,
                Name = nameFilter,
                Options = Options(target, options, profile),
            },
            agentDll,
            cancellationToken
        );
    }

    [McpServerTool, Description("Describe a table/bean/enum by name via Luban.Agent.")]
    public static async Task<string> Describe(
        [Description("Absolute path to luban.conf")] string conf,
        [Description("Table/bean/enum name or fullName substring")] string name,
        [Description("Export target; defaults to profile or all")] string? target = null,
        [Description("Optional path to Luban.Agent.dll")] string? agentDll = null,
        RunProfile? options = null,
        string? profile = null,
        CancellationToken cancellationToken = default
    )
    {
        return await RunInspectionAsync(
            new()
            {
                Mode = "describe",
                Conf = conf,
                Name = name,
                Profile = profile,
                Options = Options(target, options, profile),
            },
            agentDll,
            cancellationToken
        );
    }

    [McpServerTool, Description("Validate Luban config/data via Luban.Agent (no file output).")]
    public static async Task<string> Validate(
        [Description("Absolute path to luban.conf")] string conf,
        [Description("Export target; defaults to profile or all")] string? target = null,
        [Description("Legacy CLI arguments; prefer structured options. Cannot be combined with options/profile.")]
            string? extraArgs = null,
        [Description("Optional path to Luban.Agent.dll")] string? agentDll = null,
        [Description("Structured variants, tag filters, xargs, requiredChecks and maxDiagnostics")]
            RunProfile? options = null,
        string? profile = null,
        CancellationToken cancellationToken = default
    )
    {
        if (string.IsNullOrWhiteSpace(extraArgs))
        {
            return await RunInspectionAsync(
                new()
                {
                    Mode = "validate",
                    Conf = conf,
                    Profile = profile,
                    Options = Options(target, options, profile),
                },
                agentDll,
                cancellationToken
            );
        }

        if (options != null || profile != null)
        {
            throw new ArgumentException("extraArgs cannot be combined with options/profile");
        }

        var args = new List<string> { "validate", "--conf", conf, "-t", target ?? "all" };
        args.AddRange(SplitArgs(extraArgs));
        return await RunAgentAsync(args, agentDll, cancellationToken);
    }

    [
        McpServerTool,
        Description(
            "Query parsed records by table, typed key, JSON Pointer filters and projection. Read-only; page limit 1..1000."
        )
    ]
    public static Task<string> QueryData(
        string conf,
        DataQuery query,
        RunProfile? options = null,
        string? profile = null,
        string? agentDll = null,
        CancellationToken cancellationToken = default
    ) =>
        RunInspectionAsync(
            new()
            {
                Mode = "query",
                Conf = conf,
                Query = query,
                Profile = profile,
                Options = Options(null, options, profile),
            },
            agentDll,
            cancellationToken
        );

    [
        McpServerTool,
        Description(
            "Locate parsed records/fields in input files, JSON paths or Excel cells. Fields use JSON Pointers. Read-only."
        )
    ]
    public static Task<string> LocateSource(
        string conf,
        DataQuery query,
        RunProfile? options = null,
        string? profile = null,
        string? agentDll = null,
        CancellationToken cancellationToken = default
    ) =>
        RunInspectionAsync(
            new()
            {
                Mode = "locate",
                Conf = conf,
                Query = query,
                Profile = profile,
                Options = Options(null, options, profile),
            },
            agentDll,
            cancellationToken
        );

    [McpServerTool, Description("List named execution profiles from luban.conf. Does not load data.")]
    public static Task<string> ListProfiles(
        string conf,
        string? agentDll = null,
        CancellationToken cancellationToken = default
    ) => RunInspectionAsync(new() { Mode = "profiles", Conf = conf }, agentDll, cancellationToken);

    [
        McpServerTool,
        Description(
            "Capture a complete parsed-data snapshot with schema, sources and declared reference edges; no file writes."
        )
    ]
    public static Task<string> CreateSnapshot(
        string conf,
        RunProfile? options = null,
        string? profile = null,
        string? agentDll = null,
        CancellationToken cancellationToken = default
    ) =>
        RunInspectionAsync(
            new()
            {
                Mode = "snapshot",
                Conf = conf,
                Profile = profile,
                Options = Options(null, options, profile),
            },
            agentDll,
            cancellationToken
        );

    [
        McpServerTool,
        Description(
            "Compare a saved inspection snapshot (raw or AgentResult JSON) with current parsed data and schema. No file writes."
        )
    ]
    public static Task<string> SemanticDiff(
        string conf,
        string baseline,
        RunProfile? options = null,
        string? profile = null,
        int limit = 1000,
        string? agentDll = null,
        CancellationToken cancellationToken = default
    ) =>
        RunInspectionAsync(
            new()
            {
                Mode = "diff",
                Conf = conf,
                Baseline = baseline,
                Limit = limit,
                Profile = profile,
                Options = Options(null, options, profile),
            },
            agentDll,
            cancellationToken
        );

    [
        McpServerTool,
        Description(
            "Find incoming declared ref dependencies, including nested containers and map keys. Selected identifies the first resolved alternative."
        )
    ]
    public static Task<string> FindReferences(
        string conf,
        ReferenceQuery? query = null,
        RunProfile? options = null,
        string? profile = null,
        string? agentDll = null,
        CancellationToken cancellationToken = default
    ) =>
        RunInspectionAsync(
            new()
            {
                Mode = "references",
                Conf = conf,
                Reference = query ?? new(),
                Profile = profile,
                Options = Options(null, options, profile),
            },
            agentDll,
            cancellationToken
        );

    [
        McpServerTool,
        Description(
            "Preview replace/addRecord/removeRecord operations in memory. Reparse types, rebuild indexes and validate all effective tables; return semantic diff and direct reference impacts. Never writes input/output files."
        )
    ]
    public static Task<string> PreviewChanges(
        string conf,
        List<ProposedChange> changes,
        RunProfile? options = null,
        string? profile = null,
        int limit = 1000,
        string? agentDll = null,
        CancellationToken cancellationToken = default
    ) =>
        RunInspectionAsync(
            new()
            {
                Mode = "preview",
                Conf = conf,
                Changes = changes,
                Limit = limit,
                Profile = profile,
                Options = Options(null, options, profile),
            },
            agentDll,
            cancellationToken
        );

    [
        McpServerTool(ReadOnly = false, Destructive = true, OpenWorld = false),
        Description(
            "Modify actual records in JSON/YAML/XML/CSV/TSV sources after preview and original-loader validation. Supports replace/addRecord/removeRecord, dryRun and expectedFileHashes. Rejects Excel/binary sources. SourceFile for additions is relative to dataDir or absolute. Cancellation is honored before commit; an active file commit is allowed to finish safely."
        )
    ]
    public static Task<string> EditRecords(
        string conf,
        List<RecordEdit> edits,
        RecordEditOptions? editOptions = null,
        RunProfile? options = null,
        string? profile = null,
        int limit = 1000,
        string? agentDll = null,
        CancellationToken cancellationToken = default
    ) =>
        RunInspectionAsync(
            new()
            {
                Mode = "edit",
                Conf = conf,
                Edits = edits,
                EditOptions = editOptions,
                Limit = limit,
                Profile = profile,
                Options = Options(null, options, profile),
            },
            agentDll,
            cancellationToken
        );

    [
        McpServerTool,
        Description(
            "Generate code/data with structured options and/or a named profile. options.codeTargets/dataTargets/outputCodeDir/outputDataDir replace quoted CLI strings."
        )
    ]
    public static Task<string> GenerateConfigured(
        string conf,
        RunProfile? options = null,
        string? profile = null,
        bool strict = true,
        string? lubanDll = null,
        CancellationToken cancellationToken = default
    )
    {
        var args = new List<string>
        {
            "--conf",
            conf,
            "--optionsJson",
            JsonSerializer.Serialize(Options(null, options, profile), DataInspection.JsonOptions),
            "--errorFormat",
            "json",
        };
        if (profile != null)
        {
            args.Add("--profile");
            args.Add(profile);
        }
        if (strict)
        {
            args.Add("--strict");
        }

        return RunDotnetDllAsync(
            ResolveLubanDll(lubanDll),
            args,
            "Luban.dll not found. Set LUBAN_DLL.",
            cancellationToken
        );
    }

    private static RunProfile Options(string? target, RunProfile? options, string? profile) =>
        RunProfileResolver.Overlay(
            options ?? new(),
            new RunProfile { Target = target ?? (options?.Target == null && profile == null ? "all" : null) }
        );

    private static async Task<string> RunInspectionAsync(
        InspectionRequest request,
        string? agentDll,
        CancellationToken ct
    )
    {
        if (request.Mode != "edit")
        {
            return await RunDotnetDllAsync(
                ResolveAgentDll(agentDll),
                ["--requestStdin"],
                "Luban.Agent.dll not found. Set LUBAN_AGENT_DLL.",
                ct,
                JsonSerializer.Serialize(request, DataInspection.JsonOptions)
            );
        }

        ct.ThrowIfCancellationRequested();
        // Do not kill a writer in the middle of a multi-file commit. The child checks this signal before saving.
        var signal = Path.Combine(Path.GetTempPath(), "luban-edit-cancel-" + Guid.NewGuid().ToString("N"));
        request.CancelFile = signal;
        using var registration = ct.Register(() =>
        {
            try
            {
                File.WriteAllText(signal, "cancelled");
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        });
        try
        {
            return await RunDotnetDllAsync(
                ResolveAgentDll(agentDll),
                ["--requestStdin"],
                "Luban.Agent.dll not found. Set LUBAN_AGENT_DLL.",
                CancellationToken.None,
                JsonSerializer.Serialize(request, DataInspection.JsonOptions)
            );
        }
        finally
        {
            registration.Dispose();
            if (File.Exists(signal))
            {
                File.Delete(signal);
            }
        }
    }

    [McpServerTool, Description("Run main Luban generation (Luban.dll). Prefer --errorFormat json.")]
    public static async Task<string> Generate(
        [Description("CLI args after Luban.dll, e.g. --conf path -t client -c cs-bin -d bin -x outputCodeDir=...")]
            string args,
        [Description("Optional override path to Luban.dll")] string? lubanDll = null,
        CancellationToken cancellationToken = default
    )
    {
        if (string.IsNullOrWhiteSpace(args))
        {
            return JsonSerializer.Serialize(new { ok = false, message = "args is required" }, s_json);
        }
        var list = SplitArgs(args).ToList();
        if (!list.Any(a => string.Equals(a, "--errorFormat", StringComparison.OrdinalIgnoreCase)))
        {
            list.Add("--errorFormat");
            list.Add("json");
        }
        return await RunDotnetDllAsync(
            ResolveLubanDll(lubanDll),
            list,
            "Luban.dll not found. Set env LUBAN_DLL.",
            cancellationToken
        );
    }

    [
        McpServerTool,
        Description("Search Luban documentation markdown files. Set LUBAN_DOC to docs root or pass docsRoot.")
    ]
    public static string SearchDocs(
        [Description("Search keywords (space-separated, all must match case-insensitive)")] string query,
        [Description("Optional docs root override")] string? docsRoot = null,
        [Description("Max results")] int limit = 10
    )
    {
        var root = ResolveDocsRoot(docsRoot);
        if (root == null || !Directory.Exists(root))
        {
            return JsonSerializer.Serialize(
                new
                {
                    ok = false,
                    message = "Docs root not found. Set env LUBAN_DOC to luban-doc/docs or pass docsRoot.",
                },
                s_json
            );
        }

        var terms = query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (terms.Length == 0)
        {
            return JsonSerializer.Serialize(new { ok = false, message = "query is empty" }, s_json);
        }

        var results = new List<object>();
        foreach (var file in Directory.EnumerateFiles(root, "*.md", SearchOption.AllDirectories))
        {
            if (
                file.Contains(
                    $"{Path.DirectorySeparatorChar}_redirects{Path.DirectorySeparatorChar}",
                    StringComparison.Ordinal
                )
            )
            {
                continue;
            }
            string text;
            try
            {
                text = File.ReadAllText(file);
            }
            catch
            {
                continue;
            }

            if (!terms.All(t => text.Contains(t, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
            var snippet = ExtractSnippet(text, terms[0], 240);
            results.Add(
                new
                {
                    path = rel,
                    title = ExtractTitle(text, rel),
                    snippet,
                }
            );
            if (results.Count >= Math.Clamp(limit, 1, 50))
            {
                break;
            }
        }

        return JsonSerializer.Serialize(
            new
            {
                ok = true,
                docsRoot = root,
                count = results.Count,
                results,
            },
            s_json
        );
    }

    private static Task<string> RunAgentAsync(IReadOnlyList<string> args, string? agentDll, CancellationToken ct) =>
        RunDotnetDllAsync(ResolveAgentDll(agentDll), args, "Luban.Agent.dll not found. Set env LUBAN_AGENT_DLL.", ct);

    private static async Task<string> RunDotnetDllAsync(
        string? dll,
        IReadOnlyList<string> args,
        string missingMessage,
        CancellationToken ct,
        string? stdin = null
    )
    {
        if (dll == null)
        {
            return JsonSerializer.Serialize(new { ok = false, message = missingMessage }, s_json);
        }

        var psi = new ProcessStartInfo
        {
            FileName = "dotnet",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = stdin != null,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        psi.ArgumentList.Add(dll);
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }

        using var proc = new Process { StartInfo = psi };
        proc.Start();
        var stdoutTask = proc.StandardOutput.ReadToEndAsync(ct);
        var stderrTask = proc.StandardError.ReadToEndAsync(ct);
        try
        {
            if (stdin != null)
            {
                await proc.StandardInput.WriteAsync(stdin.AsMemory(), ct);
                proc.StandardInput.Close();
            }
            await proc.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            if (!proc.HasExited)
            {
                proc.Kill(entireProcessTree: true);
            }

            await proc.WaitForExitAsync(CancellationToken.None);
            throw;
        }
        var stdout = await stdoutTask;
        var stderr = await stderrTask;

        var reportJson = ExtractLastJsonObject(stdout) ?? ExtractLastJsonObject(stderr);
        var parsedReport = reportJson != null ? TryParseJson(reportJson) : null;
        bool reportFailed =
            parsedReport is JsonElement element
            && element.TryGetProperty("ok", out var ok)
            && ok.ValueKind == JsonValueKind.False;
        return JsonSerializer.Serialize(
            new
            {
                ok = proc.ExitCode == 0 && parsedReport != null && !reportFailed,
                exitCode = proc.ExitCode,
                report = parsedReport,
                message = parsedReport == null ? "Process did not return a JSON report" : null,
                stderr = stderr.Length > 16384 ? stderr[..16384] : stderr,
                stderrTruncated = stderr.Length > 16384,
                stdout = parsedReport == null ? (stdout.Length > 16384 ? stdout[..16384] : stdout) : null,
                stdoutTruncated = parsedReport == null && stdout.Length > 16384,
            },
            s_json
        );
    }

    private static string? ResolveAgentDll(string? overridePath)
    {
        if (!string.IsNullOrWhiteSpace(overridePath) && File.Exists(overridePath))
        {
            return Path.GetFullPath(overridePath);
        }
        var env = Environment.GetEnvironmentVariable("LUBAN_AGENT_DLL");
        if (!string.IsNullOrWhiteSpace(env) && File.Exists(env))
        {
            return Path.GetFullPath(env);
        }
        var candidates = new[]
        {
            Path.GetFullPath(
                Path.Combine(
                    AppContext.BaseDirectory,
                    "..",
                    "..",
                    "..",
                    "..",
                    "Luban.Agent",
                    "bin",
                    "Release",
                    "net10.0",
                    "Luban.Agent.dll"
                )
            ),
            Path.GetFullPath(
                Path.Combine(
                    AppContext.BaseDirectory,
                    "..",
                    "..",
                    "..",
                    "..",
                    "Luban.Agent",
                    "bin",
                    "Debug",
                    "net10.0",
                    "Luban.Agent.dll"
                )
            ),
        };
        return candidates.FirstOrDefault(File.Exists);
    }

    private static string? ResolveLubanDll(string? overridePath)
    {
        if (!string.IsNullOrWhiteSpace(overridePath) && File.Exists(overridePath))
        {
            return Path.GetFullPath(overridePath);
        }
        var env = Environment.GetEnvironmentVariable("LUBAN_DLL");
        if (!string.IsNullOrWhiteSpace(env) && File.Exists(env))
        {
            return Path.GetFullPath(env);
        }
        var candidates = new[]
        {
            Path.GetFullPath(
                Path.Combine(
                    AppContext.BaseDirectory,
                    "..",
                    "..",
                    "..",
                    "..",
                    "Luban",
                    "bin",
                    "Release",
                    "net10.0",
                    "Luban.dll"
                )
            ),
            Path.GetFullPath(
                Path.Combine(
                    AppContext.BaseDirectory,
                    "..",
                    "..",
                    "..",
                    "..",
                    "Luban",
                    "bin",
                    "Debug",
                    "net10.0",
                    "Luban.dll"
                )
            ),
        };
        return candidates.FirstOrDefault(File.Exists);
    }

    private static string? ResolveDocsRoot(string? overridePath)
    {
        if (!string.IsNullOrWhiteSpace(overridePath) && Directory.Exists(overridePath))
        {
            return Path.GetFullPath(overridePath);
        }
        var env = Environment.GetEnvironmentVariable("LUBAN_DOC");
        if (!string.IsNullOrWhiteSpace(env) && Directory.Exists(env))
        {
            return Path.GetFullPath(env);
        }
        var sibling = Path.GetFullPath(
            Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "luban-doc", "docs")
        );
        return Directory.Exists(sibling) ? sibling : null;
    }

    private static IEnumerable<string> SplitArgs(string args)
    {
        var rx = new Regex("\"([^\"]*)\"|(\\S+)");
        foreach (Match m in rx.Matches(args))
        {
            yield return m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
        }
    }

    private static string? ExtractLastJsonObject(string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text ?? "");
        string? result = null;
        for (int i = 0; i < bytes.Length; i++)
        {
            if (bytes[i] != (byte)'{')
            {
                continue;
            }

            try
            {
                var reader = new Utf8JsonReader(bytes.AsSpan(i), isFinalBlock: true, state: default);
                using var doc = JsonDocument.ParseValue(ref reader);
                if (doc.RootElement.TryGetProperty("ok", out _) && doc.RootElement.TryGetProperty("exitCode", out _))
                {
                    result = Encoding.UTF8.GetString(bytes, i, checked((int)reader.BytesConsumed));
                }

                i += checked((int)reader.BytesConsumed) - 1;
            }
            catch (JsonException) { }
        }
        return result;
    }

    private static object? TryParseJson(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<JsonElement>(json);
        }
        catch
        {
            return json;
        }
    }

    private static string ExtractTitle(string text, string fallback)
    {
        foreach (var line in text.Split('\n'))
        {
            var t = line.Trim();
            if (t.StartsWith("# "))
            {
                return t[2..].Trim();
            }
        }
        return fallback;
    }

    private static string ExtractSnippet(string text, string term, int maxLen)
    {
        var idx = text.IndexOf(term, StringComparison.OrdinalIgnoreCase);
        if (idx < 0)
        {
            idx = 0;
        }
        var start = Math.Max(0, idx - 40);
        var len = Math.Min(maxLen, text.Length - start);
        return text.Substring(start, len).Replace('\r', ' ').Replace('\n', ' ');
    }
}
