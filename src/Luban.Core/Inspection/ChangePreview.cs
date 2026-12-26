using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Luban.Datas;
using Luban.Defs;
using Luban.Diagnostics;
using Luban.Pipeline;
using Luban.Types;
using Luban.Utils;
using Luban.Validator;

namespace Luban.Inspection;

public class ProposedChange
{
    public string Op { get; set; } = "replace";
    public string Table { get; set; }
    public JsonNode Key { get; set; }
    public int? RecordIndex { get; set; }
    public string Path { get; set; } = "";
    public JsonNode Value { get; set; }
    public bool CheckExpected { get; set; }
    public JsonNode Expected { get; set; }
}

public sealed class PreviewResult
{
    [System.Text.Json.Serialization.JsonIgnore]
    public InspectionSnapshot CandidateSnapshot { get; set; }
    public bool Preview { get; set; } = true;
    public bool Applied { get; set; }
    public bool CandidateParsed { get; set; }
    public bool CandidateIndexed { get; set; }
    public bool ImpactAnalysisCompleted { get; set; }
    public SemanticDiffResult Diff { get; set; }
    public string DiffUnavailableReason { get; set; }
    public ValidationReport BaselineValidation { get; set; }
    public long TotalImpacts { get; set; }
    public bool ImpactsTruncated => TotalImpacts > Impacts.Count;
    public List<ReferenceOccurrence> Impacts { get; set; } = new();
    public string ImpactCoverage { get; set; } =
        "direct declared references to changed or removed records; no transitive code/asset dependencies";
}

public static class ChangePreview
{
    public static (PreviewResult Result, DiagnosticReport Report) Run(
        RunSession session,
        GenerationContext ctx,
        PipelineArguments args,
        InspectionSnapshot baseline,
        ValidationReport baselineValidation,
        IReadOnlyList<ProposedChange> changes,
        int limit = 1000
    )
    {
        if (changes == null || changes.Count is < 1 or > 1000)
        {
            throw DataInspection.Usage("preview requires 1..1000 proposed changes");
        }

        if (limit is < 1 or > 10000)
        {
            throw DataInspection.Usage("preview limit must be 1..10000");
        }

        var candidate = JsonSerializer
            .SerializeToNode(baseline, DataInspection.JsonOptions)
            .Deserialize<InspectionSnapshot>(DataInspection.JsonOptions);
        foreach (var change in changes)
        {
            Apply(candidate, change);
        }

        var result = new PreviewResult { BaselineValidation = baselineValidation };
        var scope = session.CreateChild();
        scope.Validation.Start(args);
        Exception failure = null;
        try
        {
            DefAssembly candidateSchema;
            try
            {
                candidateSchema = ctx.Assembly.Fork(scope.Validators);
            }
            catch
            {
                scope.Validation.Stage("schema", "failed", "preview_schema_compilation_failed");
                throw;
            }
            ctx = Luban.Schema.SchemaCompilation.Initialize(scope, candidateSchema, ctx.IncludeTags, ctx.ExcludeTags);
            scope.Validation.SchemaReady(ctx);
            scope.Validation.Scope.RecordPolicy =
                "inMemoryPreviewOfEffectiveRecords; unchecked records retain their validation policy";
            ctx.LoadTextResources();
            var parsed = new Dictionary<DefTable, List<Record>>();
            try
            {
                foreach (var table in ctx.Tables)
                {
                    var source = DataInspection.Table(candidate, table.FullName);
                    var records = new List<Record>();
                    foreach (var record in source.Records)
                    {
                        ValidateShape(table.ValueTType, record.Value);
                        var loader = scope.DataLoaders.CreateDataLoader("json");
                        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(record.Value.ToJsonString()));
                        loader.Load("<preview>", null, stream);
                        var data = loader.ReadOne(table.ValueTType).Data;
                        var origin = SemanticDiff.Source(record, "");
                        var rebuilt = new Record(data, origin?.File, record.Tags)
                        {
                            SourceFile = origin?.File,
                            SourceSheet = origin?.Sheet,
                            SourcePath = origin?.Path,
                        };
                        DataInspection.Encode(table.ValueTType, data, source: (pointer, path) =>
                            rebuilt.Locations[path] = SemanticDiff.Source(record, pointer)
                                ?? new DiagnosticSource { Proposed = true }
                        );
                        records.Add(rebuilt);
                    }
                    parsed[table] = records;
                    scope.Validation.Stage("type", "passed");
                    scope.Validation.RecordLoaded(table, records.Count);
                }
            }
            catch
            {
                scope.Validation.Stage("type", "failed", "preview_parse_failed");
                throw;
            }
            result.CandidateParsed = true;
            try
            {
                foreach (var pair in parsed)
                {
                    ctx.AddDataTable(pair.Key, pair.Value, null);
                }

                scope.Validation.Stage("index", "passed");
            }
            catch
            {
                scope.Validation.Stage("index", "failed", "preview_index_failed");
                throw;
            }
            result.CandidateIndexed = true;
            new DataValidatorContext(ctx).ValidateTables(ctx.Tables);
            scope.Validation.Complete();
            candidate = DataInspection.Capture(ctx, scope.Validation.Scope);
        }
        catch (Exception e)
        {
            failure = e;
        }
        try
        {
            result.Diff = SemanticDiff.Compare(baseline, candidate, limit);
        }
        catch (LubanException e) when (failure != null && e.Diagnostic?.Category == "cli")
        {
            result.DiffUnavailableReason = e.Diagnostic.Message;
        }
        result.ImpactAnalysisCompleted = result.CandidateIndexed;
        foreach (var reference in baseline.References.Where(r => result.CandidateIndexed && r.Resolved))
        {
            var beforeTable = DataInspection.Table(baseline, reference.TargetTable);
            var afterTable = DataInspection.Table(candidate, reference.TargetTable);
            bool impacted = reference.TargetKeys.Any(key =>
            {
                var beforeRecord = beforeTable.Records.First(r => DataInspection.MatchesKey(beforeTable, r, key));
                var afterRecord = afterTable.Records.FirstOrDefault(r => DataInspection.MatchesKey(afterTable, r, key));
                return afterRecord == null || !DataInspection.Equal(beforeRecord.Value, afterRecord.Value);
            });
            if (!impacted)
            {
                continue;
            }

            result.TotalImpacts++;
            if (result.Impacts.Count < limit)
            {
                result.Impacts.Add(reference);
            }
        }
        result.CandidateSnapshot = candidate;
        return (result, scope.Validation.Report(failure));
    }

    internal static void Apply(InspectionSnapshot snapshot, ProposedChange change)
    {
        if (change == null)
        {
            throw DataInspection.Usage("A proposed change cannot be null");
        }

        if (change.Op is not ("replace" or "addRecord" or "removeRecord"))
        {
            throw DataInspection.Usage($"Unknown preview operation '{change.Op}'");
        }

        DataInspection.ValidatePointer(change.Path);
        var table = DataInspection.Table(snapshot, change.Table);
        if (change.Op == "addRecord")
        {
            if (change.Key != null || change.RecordIndex.HasValue || change.Path != "" || change.CheckExpected)
            {
                throw DataInspection.Usage(
                    "addRecord accepts a whole value only; no key, recordIndex, path or expected guard"
                );
            }

            if (change.Value is not JsonObject)
            {
                throw DataInspection.Usage("addRecord requires an object value");
            }

            var record = new InspectionRecord
            {
                Value = change.Value.DeepClone(),
                Key = new JsonObject(),
                RecordIndex = table.Records.Count == 0 ? 0 : table.Records.Max(r => r.RecordIndex) + 1,
            };
            foreach (var field in table.Indexes)
            {
                record.Key[field] = record.Value[field]?.DeepClone();
            }

            record.Sources[""] = new DiagnosticSource { Proposed = true };
            table.Records.Add(record);
            return;
        }
        if (change.Key == null && !change.RecordIndex.HasValue && table.Mode != "one")
        {
            throw DataInspection.Usage("replace/removeRecord requires a key or recordIndex");
        }

        var matches = table
            .Records.Where(r =>
                DataInspection.MatchesKey(table, r, change.Key)
                && (!change.RecordIndex.HasValue || r.RecordIndex == change.RecordIndex)
            )
            .ToList();
        if (matches.Count != 1)
        {
            throw DataInspection.Usage("A proposed change must select exactly one record");
        }

        var target = matches[0];
        if (!DataInspection.TryGet(target.Value, change.Path, out var old))
        {
            throw DataInspection.Usage($"Preview path '{change.Path}' does not exist");
        }

        if (change.CheckExpected && !DataInspection.Equal(old, change.Expected))
        {
            throw new LubanException("error.data.preview_conflict", change.Path)
            {
                Diagnostic = new DiagnosticItem
                {
                    Category = "data",
                    Code = "error.data.preview_conflict",
                    Table = table.Name,
                    RecordKey = target.Key,
                    FieldPath = change.Path,
                    ActualValue = old,
                    Expected = change.Expected,
                    Source = SemanticDiff.Source(target, change.Path),
                    Message = "Proposed change expected value does not match the current value",
                },
            };
        }

        if (change.Op == "removeRecord")
        {
            if (change.Path != "" || change.Value != null)
            {
                throw DataInspection.Usage("removeRecord accepts no field path or replacement value");
            }

            table.Records.Remove(target);
            return;
        }
        if (change.Path == "")
        {
            if (change.Value is not JsonObject)
            {
                throw DataInspection.Usage("Whole-record replacement requires an object");
            }

            target.Value = change.Value.DeepClone();
        }
        else
        {
            var parentPointer = change.Path[..change.Path.LastIndexOf('/')];
            DataInspection.TryGet(target.Value, parentPointer, out var parent);
            var token = DataInspection.Tokens(change.Path).Last();
            if (parent is JsonObject obj)
            {
                obj[token] = change.Value?.DeepClone();
            }
            else if (parent is JsonArray array && int.TryParse(token, out var i))
            {
                array[i] = change.Value?.DeepClone();
            }
            else
            {
                throw DataInspection.Usage("Invalid replacement parent");
            }
        }
        var source = SemanticDiff.Source(target, change.Path);
        foreach (
            var pointer in target
                .Sources.Keys.Where(p => p == change.Path || p.StartsWith(change.Path + "/", StringComparison.Ordinal))
                .ToList()
        )
        {
            target.Sources.Remove(pointer);
        }

        target.Sources[change.Path] = new DiagnosticSource
        {
            Proposed = true,
            File = source?.File,
            Sheet = source?.Sheet,
            Cell = source?.Cell,
            Path = source?.Path,
        };
        foreach (var field in table.Indexes)
        {
            target.Key[field] = target.Value?[field]?.DeepClone();
        }
    }

    private static void ValidateShape(TType type, JsonNode value)
    {
        if (value == null)
        {
            return; // The loader enforces nullability.
        }

        if (type is TBean beanType && value is JsonObject obj)
        {
            var bean = beanType.DefBean;
            if (beanType.IsDynamic)
            {
                bean = DataUtil.GetImplTypeByNameOrAlias(bean, obj["$type"]?.GetValue<string>());
            }

            var fields = bean.HierarchyFields.ToDictionary(f => f.Name);
            foreach (var pair in obj)
            {
                if (pair.Key == "$type" && beanType.IsDynamic)
                {
                    continue;
                }

                if (!fields.TryGetValue(pair.Key, out var field))
                {
                    throw DataInspection.Usage($"Unknown preview field '{bean.FullName}.{pair.Key}'");
                }

                ValidateShape(field.CType, pair.Value);
            }
        }
        else if (type is TMap map && value is JsonArray entries)
        {
            foreach (var entry in entries)
            {
                if (entry is not JsonArray pair || pair.Count != 2)
                {
                    throw DataInspection.Usage("Map entries must be [key,value] pairs");
                }

                ValidateShape(map.KeyType, pair[0]);
                ValidateShape(map.ValueType, pair[1]);
            }
        }
        else if (type.ElementType != null && value is JsonArray array)
        {
            foreach (var entry in array)
            {
                ValidateShape(type.ElementType, entry);
            }
        }
    }
}
