using System.Text.Json;
using System.Text.Json.Nodes;
using Luban.CustomBehaviour;
using Luban.Diagnostics;
using Luban.Pipeline;
using Luban.Schema;
using Luban.Utils;
using Luban.Validator;

namespace Luban.Inspection;

public sealed class RecordEdit : ProposedChange
{
    /// <summary>For additions: destination file, absolute or relative to dataDir.</summary>
    public string SourceFile { get; set; }
    public string SourceSelector { get; set; }
}

public sealed class RecordEditOptions
{
    public bool DryRun { get; set; }
    public Dictionary<string, string> ExpectedFileHashes { get; set; }
}

public sealed class EditedSourceFile
{
    public string File { get; set; }
    public string BeforeHash { get; set; }
    public string AfterHash { get; set; }
    public bool Created { get; set; }
    public bool Deleted { get; set; }
}

public sealed class RecordEditResult
{
    public bool Applied { get; set; }
    public bool DryRun { get; set; }
    public bool NoChanges { get; set; }
    public string CommitState { get; set; } = "notStarted";
    public bool RecoveryRequired => CommitState == "rollbackIncomplete";
    public PreviewResult Preview { get; set; }
    public List<EditedSourceFile> Files { get; set; } = new();
}

public static class RecordEditor
{
    public static LubanException Error(string code, string message, string file = null, object details = null) =>
        new("error.edit." + code, message)
        {
            Diagnostic = new DiagnosticItem
            {
                Category = "data",
                Code = "error.edit." + code,
                Message = message,
                File = file,
                Expected = details,
            },
        };

    /// <summary>Enable before schema/data loading so guards refer to the bytes actually parsed.</summary>
    public static void Begin(PipelineArguments args, TextSourceFiles files)
    {
        files.Enabled = true;
        files.Capture(Path.Combine(args.Config.ConfigDir, args.Config.ConfigFileName));
        foreach (var import in args.Config.Imports)
        {
            files.Capture(import.FileName);
        }
    }

    public static (RecordEditResult Result, DiagnosticReport Report) Run(
        RunSession session,
        GenerationContext ctx,
        PipelineArguments args,
        InspectionSnapshot baseline,
        IReadOnlyList<RecordEdit> edits,
        RecordEditOptions options = null,
        int limit = 1000,
        Func<bool> cancellationRequested = null
    )
    {
        options ??= new();
        var result = new RecordEditResult { DryRun = options.DryRun };
        var scope = session.CreateChild();
        var files = session.SourceFiles;
        try
        {
            if (!files.Enabled)
            {
                throw Error("source_snapshot_missing", "RecordEditor.Begin must run before loading schema/data");
            }

            if (edits == null || edits.Count is < 1 or > 1000)
            {
                throw DataInspection.Usage("edit requires 1..1000 operations");
            }

            if (cancellationRequested?.Invoke() == true)
            {
                throw Error("cancelled", "Record editing was cancelled before commit");
            }

            files.Guard();
            foreach (var pair in options.ExpectedFileHashes ?? new())
            {
                var file = Path.GetFullPath(Path.Combine(args.Config.InputDataDir, pair.Key));
                var actualHash = files.Find(file)?.Hash;
                if (
                    actualHash == null
                    || pair.Value == null
                    || pair.Value.Length != 64
                    || pair.Value.Any(c => !Uri.IsHexDigit(c))
                    || actualHash != pair.Value.ToLowerInvariant()
                )
                {
                    throw Error(
                        "source_conflict",
                        "Expected file hash does not match the loaded source",
                        file,
                        new { expected = pair.Value, actual = actualHash }
                    );
                }
            }
            var shadow = JsonSerializer
                .SerializeToNode(baseline, DataInspection.JsonOptions)
                .Deserialize<InspectionSnapshot>(DataInspection.JsonOptions);
            int addedId = -1;
            foreach (var edit in edits)
            {
                if (edit == null)
                {
                    throw DataInspection.Usage("An edit cannot be null");
                }

                var table = DataInspection.Table(shadow, edit.Table);
                RecordOrigin destination = null;
                if (edit.Op == "addRecord")
                {
                    destination = Destination(files, args, table.Name, edit, addedId--);
                }
                else
                {
                    var selected = table
                        .Records.Where(r =>
                            DataInspection.MatchesKey(table, r, edit.Key)
                            && (!edit.RecordIndex.HasValue || r.RecordIndex == edit.RecordIndex)
                        )
                        .ToList();
                    if (selected.Count != 1)
                    {
                        throw DataInspection.Usage("An edit must select exactly one record");
                    }

                    var origin = selected[0].Origin
                        ?? throw Error("source_snapshot_missing", "No original record address is available");
                    CheckFormat(origin);
                    if (
                        edit.SourceFile != null
                        && !TextSourceFiles.PathComparer.Equals(
                            origin.File,
                            Path.GetFullPath(Path.Combine(args.Config.InputDataDir, edit.SourceFile))
                        )
                    )
                    {
                        throw DataInspection.Usage("SourceFile does not match the selected record");
                    }

                    if (edit.SourceSelector != null && edit.SourceSelector != origin.Selector)
                    {
                        throw DataInspection.Usage("SourceSelector does not match the selected record");
                    }
                }
                ChangePreview.Apply(shadow, edit);
                if (destination != null)
                {
                    table.Records.Last().Origin = destination;
                }
            }
            var mutations = Mutations(ctx, baseline, shadow);
            var replacements = new Dictionary<string, byte[]>(TextSourceFiles.PathComparer);
            foreach (var group in mutations.GroupBy(m => m.Origin.File, TextSourceFiles.PathComparer))
            {
                var formats = group.Select(m => m.Origin.Format).Distinct().ToList();
                if (formats.Count != 1)
                {
                    throw Error(
                        "unsupported_source",
                        "A file cannot be edited through different loader formats",
                        group.Key
                    );
                }

                var format = formats[0];
                if (
                    !scope.CustomBehaviour.TryCreateBehaviour<ITextDataEditor, TextDataEditorAttribute>(
                        format,
                        out var editor,
                        scope.Validation.Messages
                    )
                )
                {
                    throw Error("unsupported_source", $"No text writer for {format}", group.Key);
                }

                RegularPath(group.Key);
                var original = files.Find(group.Key)?.Bytes;
                var changed = editor.Rewrite(original, group.ToList());
                if (
                    original == null && changed == null
                    || original != null && changed != null && original.AsSpan().SequenceEqual(changed)
                )
                {
                    continue;
                }

                replacements[group.Key] = changed;
                result.Files.Add(
                    new EditedSourceFile
                    {
                        File = group.Key,
                        BeforeHash = original == null ? null : TextSourceFiles.Hash(original),
                        AfterHash = changed == null ? null : TextSourceFiles.Hash(changed),
                        Created = original == null,
                        Deleted = changed == null,
                    }
                );
            }
            result.NoChanges = replacements.Count == 0;
            var preview = ChangePreview.Run(
                session,
                ctx,
                args,
                baseline,
                session.Validation.Report().Validation,
                edits,
                limit
            );
            result.Preview = preview.Result;
            if (!preview.Report.Ok || !preview.Result.CandidateParsed || !preview.Result.CandidateIndexed)
            {
                return (result, preview.Report);
            }

            foreach (var pair in replacements)
            {
                scope.SourceFiles.Overlay[pair.Key] = pair.Value;
            }

            scope.Validation.Start(args);
            GenerationContext candidate;
            try
            {
                candidate = SchemaCompilation.Compile(args.Fork(scope.Config), scope);
                scope.Validation.SchemaReady(candidate);
            }
            catch
            {
                scope.Validation.Stage("schema", "failed", "edit_schema_reload_failed");
                throw;
            }
            candidate.LoadDatas();
            new DataValidatorContext(candidate).ValidateTables(candidate.Tables);
            scope.Validation.Complete();
            var report = scope.Validation.Report();
            if (!report.Ok)
            {
                return (result, report);
            }

            var actual = DataInspection.Capture(candidate, scope.Validation.Scope);
            if (SemanticDiff.Compare(preview.Result.CandidateSnapshot, actual, 1).HasChanges)
            {
                throw Error(
                    "roundtrip_mismatch",
                    "Written-source candidates do not reproduce exactly the requested effective data changes"
                );
            }

            files.Guard();
            if (cancellationRequested?.Invoke() == true)
            {
                throw Error("cancelled", "Record editing was cancelled before commit");
            }

            if (!options.DryRun && replacements.Count > 0)
            {
                result.CommitState = "committing";
                TextFileCommit.Save(files, replacements);
                result.Applied = true;
                result.CommitState = "committed";
            }
            return (result, report);
        }
        catch (Exception e)
        {
            if (result.CommitState == "committing")
            {
                result.CommitState = e is LubanException { Diagnostic.Code: "error.edit.rollback_incomplete" }
                    ? "rollbackIncomplete"
                    : "rolledBack";
            }

            return (result, scope.Validation.Report(e));
        }
        finally
        {
            files.Overlay.Clear();
        }
    }

    private static List<TextRecordMutation> Mutations(
        GenerationContext ctx,
        InspectionSnapshot before,
        InspectionSnapshot after
    )
    {
        var result = new List<TextRecordMutation>();
        foreach (var oldTable in before.Tables)
        {
            var table = ctx.Tables.Single(t => t.FullName == oldTable.Name);
            var remaining = DataInspection.Table(after, oldTable.Name).Records.ToDictionary(r => OriginId(r.Origin));
            foreach (var record in oldTable.Records)
            {
                var id = OriginId(record.Origin);
                remaining.Remove(id, out var updated);
                if (updated != null && DataInspection.Equal(record.Value, updated.Value))
                {
                    continue;
                }

                CheckFormat(record.Origin);
                result.Add(
                    new TextRecordMutation
                    {
                        Origin = record.Origin,
                        Type = table.ValueTType,
                        Before = (JsonObject)record.Value,
                        After = (JsonObject)updated?.Value,
                    }
                );
            }
            foreach (var added in remaining.Values)
            {
                CheckFormat(added.Origin);
                result.Add(
                    new TextRecordMutation
                    {
                        Origin = added.Origin,
                        Type = table.ValueTType,
                        After = (JsonObject)added.Value,
                    }
                );
            }
        }
        return result;
    }

    private static string OriginId(RecordOrigin origin)
    {
        if (origin == null)
        {
            throw Error("source_snapshot_missing", "A source record address is missing");
        }

        var file = OperatingSystem.IsWindows() ? origin.File.ToUpperInvariant() : origin.File;
        return JsonSerializer.Serialize(
            new
            {
                file,
                origin.Selector,
                origin.Index,
            }
        );
    }

    private static void CheckFormat(RecordOrigin origin)
    {
        var ext = Path.GetExtension(origin.File).TrimStart('.').ToLowerInvariant();
        if (!TextSourceFiles.WritableFormats.Contains(ext) || !TextSourceFiles.WritableFormats.Contains(origin.Format))
        {
            throw Error(
                "unsupported_source",
                $"Record writes support JSON, YAML, XML, CSV and TSV only; '{ext}' is read-only",
                origin.File
            );
        }
    }

    private static RecordOrigin Destination(
        TextSourceFiles files,
        PipelineArguments args,
        string table,
        RecordEdit edit,
        int id
    )
    {
        var inputs = files
            .Inputs.Where(i => i.Table == table && (edit.SourceSelector == null || edit.SourceSelector == i.Selector))
            .ToList();
        var candidates = new List<(string File, string Selector)>();
        if (edit.SourceFile == null)
        {
            foreach (var source in files.Files)
            {
                foreach (
                    var input in inputs.Where(i =>
                        i.Directory
                            ? TextSourceFiles.Under(source.File, i.Path)
                            : TextSourceFiles.PathComparer.Equals(source.File, i.Path)
                    )
                )
                {
                    candidates.Add((source.File, input.Selector));
                }
            }
        }
        else
        {
            var full = Path.GetFullPath(Path.Combine(args.Config.InputDataDir, edit.SourceFile));
            foreach (
                var input in inputs.Where(i =>
                    i.Directory
                        ? TextSourceFiles.Under(full, i.Path)
                        : TextSourceFiles.PathComparer.Equals(full, i.Path)
                )
            )
            {
                candidates.Add((full, input.Selector));
            }
        }
        candidates = candidates.Distinct().ToList();
        if (candidates.Count != 1)
        {
            throw DataInspection.Usage(
                "addRecord requires an unambiguous SourceFile/SourceSelector belonging to the table's existing inputs"
            );
        }

        var destination = candidates[0];
        if (files.Find(destination.File) == null && File.Exists(destination.File))
        {
            throw Error(
                "source_conflict",
                "Destination already exists outside the loaded source snapshot",
                destination.File
            );
        }

        var relative = Path.GetRelativePath(args.Config.InputDataDir, destination.File);
        if (
            relative
                .Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                .Any(p => p.StartsWith('.') || p.StartsWith('_') || p.StartsWith('~'))
            || destination.File.EndsWith(".meta", StringComparison.Ordinal)
        )
        {
            throw DataInspection.Usage("Destination must be a normal, collected input file");
        }

        var origin = new RecordOrigin
        {
            File = destination.File,
            Format = Path.GetExtension(destination.File).TrimStart('.').ToLowerInvariant(),
            Selector = destination.Selector,
            Collection = FileUtil.IsExcelFile(destination.File) || destination.Selector?.StartsWith('*') == true,
            Index = id,
        };
        CheckFormat(origin);
        return origin;
    }

    internal static void RegularPath(string file)
    {
        if (!Directory.Exists(Path.GetDirectoryName(file)))
        {
            throw Error("unsupported_source", "Destination parent directory must already exist", file);
        }

        for (var path = file; path != null; path = Path.GetDirectoryName(path))
        {
            if (
                (File.Exists(path) || Directory.Exists(path))
                && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0
            )
            {
                throw Error(
                    "unsupported_source",
                    "Atomic record editing requires regular files/directories, without symbolic links",
                    file
                );
            }
        }

        if (File.Exists(file) && (File.GetAttributes(file) & FileAttributes.ReadOnly) != 0)
        {
            throw Error("source_readonly", "Source file is read-only", file);
        }
    }
}
