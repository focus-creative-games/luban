using System.Text.Json;
using System.Text.Json.Nodes;
using Luban.Datas;
using Luban.DataVisitors;
using Luban.Defs;
using Luban.Diagnostics;
using Luban.Validator;

namespace Luban.Inspection;

public sealed class ReferenceOccurrence
{
    public string FromTable { get; set; }
    public JsonObject FromKey { get; set; }
    public int RecordIndex { get; set; }
    public string Path { get; set; }
    public JsonNode Value { get; set; }
    public string TargetTable { get; set; }
    public string TargetIndex { get; set; }
    public JsonObject TargetKey { get; set; }
    public bool Resolved { get; set; }
    public bool Selected { get; set; }
    public DiagnosticSource Source { get; set; }
    public DiagnosticSource TargetSource { get; set; }
}

public sealed class ReferenceQuery
{
    public string Table { get; set; }
    public JsonNode Key { get; set; }
    public int Offset { get; set; }
    public int Limit { get; set; } = 100;
    public bool IncludeAlternatives { get; set; } = true;
}

public static class ReferenceInspection
{
    public static List<ReferenceOccurrence> Capture(GenerationContext ctx)
    {
        var result = new List<ReferenceOccurrence>();
        var tables = ctx.Tables.ToDictionary(t => t.FullName, StringComparer.Ordinal);
        foreach (var table in ctx.Tables.OrderBy(t => t.FullName, StringComparer.Ordinal))
        foreach (var record in ctx.GetTableAllDataList(table))
            DataInspection.Encode(table.ValueTType, record.Data, inspect: (pointer, fieldPath, type, value) =>
            {
                if (value == null) return;
                foreach (var validator in type.Validators.OfType<IReferenceValidator>())
                {
                    if (validator.Targets.Any(t => t.IgnoreDefault) && value.Apply(IsDefaultValueVisitor.Ins)) continue;
                    bool selected = false;
                    foreach (var target in validator.Targets)
                    {
                        var targetTable = tables[target.Table];
                        Record found = null;
                        var index = string.IsNullOrEmpty(target.Index) ? targetTable.Index : target.Index;
                        var info = ctx.GetTableDataInfo(targetTable);
                        if (targetTable.IsMapTable) info.FinalRecordMap.TryGetValue(value, out found);
                        else if (targetTable.IsListTable && info.FinalRecordMapByIndexs != null &&
                                 info.FinalRecordMapByIndexs.TryGetValue(index, out var indexMap)) indexMap.TryGetValue(value, out found);
                        result.Add(new ReferenceOccurrence
                        {
                            FromTable = table.FullName, FromKey = DataInspection.Key(table, record), RecordIndex = record.AutoIndex,
                            Path = pointer, Value = JsonSerializer.SerializeToNode(ValidationSession.Value(value)),
                            TargetTable = target.Table, TargetIndex = index, Resolved = found != null,
                            Selected = found != null && !selected, TargetKey = found == null ? null : DataInspection.Key(targetTable, found),
                            Source = record.GetSource(fieldPath), TargetSource = found?.GetSource(index)
                        });
                        selected |= found != null;
                    }
                }
            });
        return result;
    }

    public static object Query(InspectionSnapshot snapshot, ReferenceQuery query)
    {
        query ??= new();
        if (query.Offset < 0 || query.Limit is < 1 or > 1000) throw DataInspection.Usage("offset must be nonnegative; limit must be 1..1000");
        var target = query.Table == null ? null : DataInspection.Table(snapshot, query.Table);
        if (query.Key != null && target == null) throw DataInspection.Usage("A reference key requires a target table");
        if (target != null) DataInspection.ValidateKey(target, query.Key);
        var matches = snapshot.References.Where(r => (target == null || r.TargetTable == target.Name) &&
            (query.IncludeAlternatives || r.Selected) && (query.Key == null || MatchKey(r, target, query.Key))).ToList();
        var entries = matches.Skip(query.Offset).Take(query.Limit).ToList();
        return new { total = matches.Count, query.Offset, query.Limit, hasMore = query.Offset + entries.Count < matches.Count, references = entries,
            coverage = "declared-ref-validators; includes nested values and map keys; no implicit code or asset dependencies" };
    }

    private static bool MatchKey(ReferenceOccurrence reference, InspectionTable target, JsonNode key)
    {
        if (reference.TargetKey != null)
            return DataInspection.MatchesKey(target, new InspectionRecord { Key = reference.TargetKey }, key);
        if (key is JsonObject obj)
        {
            if (obj.Count != 1 || !obj.ContainsKey(reference.TargetIndex)) return false;
            return DataInspection.Equal(obj[reference.TargetIndex], reference.Value);
        }
        if (target.Indexes.Count != 1) throw DataInspection.Usage("Multiple indexes require an object key");
        return DataInspection.Equal(key, reference.Value);
    }
}
