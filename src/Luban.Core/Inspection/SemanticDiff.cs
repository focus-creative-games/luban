using System.Text.Json;
using System.Text.Json.Nodes;
using Luban.Diagnostics;

namespace Luban.Inspection;

public sealed class SemanticChange
{
    public string Kind { get; set; }
    public string Table { get; set; }
    public JsonObject Key { get; set; }
    public int? RecordIndex { get; set; }
    public string Path { get; set; }
    public bool BeforeExists { get; set; }
    public bool AfterExists { get; set; }
    public JsonNode Before { get; set; }
    public JsonNode After { get; set; }
    public DiagnosticSource BeforeSource { get; set; }
    public DiagnosticSource AfterSource { get; set; }
}

public sealed class SemanticDiffResult
{
    public int Version { get; set; } = 1;
    public bool ScopeChanged { get; set; }
    public bool HasChanges => ScopeChanged || TotalChanges > 0;
    public long TotalChanges { get; set; }
    public long OmittedChanges => TotalChanges - Changes.Count;
    public bool Truncated => OmittedChanges > 0;
    public List<string> AffectedTables { get; set; } = new();
    public List<SemanticChange> Changes { get; set; } = new();
}

public static class SemanticDiff
{
    public static InspectionSnapshot ReadSnapshot(string file)
    {
        try
        {
            var root = JsonNode.Parse(File.ReadAllText(file));
            var snapshot = root is JsonObject obj && obj.ContainsKey("result") ? obj["result"] : root;
            if (
                snapshot is not JsonObject snapshotObject
                || snapshotObject["version"] is not JsonValue version
                || !version.TryGetValue<int>(out var snapshotVersion)
                || snapshotVersion != 1
            )
            {
                throw DataInspection.Usage("Expected a version 1 inspection snapshot");
            }

            var parsed = snapshot?.Deserialize<InspectionSnapshot>(DataInspection.JsonOptions);
            if (
                parsed?.Version != 1
                || parsed.Tables == null
                || parsed.Schema?.Version != Schema.SchemaJsonExporter.FormatVersion
                || parsed.Schema.Tables == null
                || parsed.Schema.Beans == null
                || parsed.Schema.Enums == null
            )
            {
                throw DataInspection.Usage("Expected a version 1 snapshot with a supported compiled schema");
            }

            if (
                parsed.Tables.Any(t =>
                    t == null
                    || string.IsNullOrWhiteSpace(t.Name)
                    || t.Records == null
                    || t.Indexes == null
                    || t.Mode is not ("map" or "list" or "one")
                    || t.Indexes.Any(string.IsNullOrWhiteSpace)
                    || t.Records.Any(r => r?.Key == null || r.Sources == null || r.Value is not JsonObject)
                )
                || parsed.Schema.Tables.Any(t => t?.FullName == null)
                || parsed.Schema.Beans.Any(b => b?.Fields == null || b.Fields.Any(f => f?.Name == null))
                || parsed.Schema.Enums.Any(e => e?.Items == null || e.Items.Any(i => i?.Name == null))
            )
            {
                throw DataInspection.Usage("Malformed inspection snapshot");
            }

            return parsed;
        }
        catch (JsonException e)
        {
            throw DataInspection.Usage("Invalid snapshot JSON: " + e.Message);
        }
        catch (IOException e)
        {
            throw DataInspection.Usage("Cannot read snapshot: " + e.Message);
        }
    }

    public static SemanticDiffResult Compare(InspectionSnapshot before, InspectionSnapshot after, int limit = 1000)
    {
        if (limit is < 1 or > 10000)
        {
            throw DataInspection.Usage("diff limit must be 1..10000");
        }

        var result = new SemanticDiffResult { ScopeChanged = !DataInspection.Equal(Scope(before), Scope(after)) };
        var affected = new SortedSet<string>(StringComparer.Ordinal);
        void Add(SemanticChange change)
        {
            result.TotalChanges++;
            if (change.Table != null)
            {
                affected.Add(change.Table);
            }

            if (result.Changes.Count < limit)
            {
                result.Changes.Add(change);
            }
        }
        Walk(Scope(before), Scope(after), "", true, true, (path, a, b, ae, be) =>
            Add(
                new SemanticChange
                {
                    Kind = "scope",
                    Path = path,
                    Before = a,
                    After = b,
                    BeforeExists = ae,
                    AfterExists = be,
                }
            )
        );
        Walk(SchemaContract(before), SchemaContract(after), "", true, true, (path, a, b, ae, be) =>
            Add(
                new SemanticChange
                {
                    Kind = "schema",
                    Path = path,
                    Before = a,
                    After = b,
                    BeforeExists = ae,
                    AfterExists = be,
                }
            )
        );
        var oldTables = UniqueTables(before);
        var newTables = UniqueTables(after);
        foreach (var name in oldTables.Keys.Union(newTables.Keys).OrderBy(n => n, StringComparer.Ordinal))
        {
            oldTables.TryGetValue(name, out var oldTable);
            newTables.TryGetValue(name, out var newTable);
            // Changing identity definitions cannot safely pair records across the two tables.
            bool compatible =
                oldTable != null
                && newTable != null
                && oldTable.Mode == newTable.Mode
                && oldTable.IsUnionIndex == newTable.IsUnionIndex
                && oldTable.Indexes.SequenceEqual(newTable.Indexes);
            var oldRecords = Records(oldTable);
            var newRecords = Records(newTable);
            if (!compatible)
            {
                foreach (var record in oldRecords.Values)
                {
                    RecordChange("removed", record, null);
                }

                foreach (var record in newRecords.Values)
                {
                    RecordChange("added", null, record);
                }

                continue;
            }
            foreach (var id in oldRecords.Keys.Union(newRecords.Keys).OrderBy(n => n, StringComparer.Ordinal))
            {
                oldRecords.TryGetValue(id, out var a);
                newRecords.TryGetValue(id, out var b);
                if (a == null || b == null)
                {
                    RecordChange(a == null ? "added" : "removed", a, b);
                    continue;
                }
                Walk(a.Value, b.Value, "", true, true, (path, av, bv, ae, be) =>
                    Add(
                        new SemanticChange
                        {
                            Kind = "modified",
                            Table = name,
                            Key = b.Key,
                            RecordIndex = b.RecordIndex,
                            Path = path,
                            Before = av,
                            After = bv,
                            BeforeExists = ae,
                            AfterExists = be,
                            BeforeSource = Source(a, path),
                            AfterSource = Source(b, path),
                        }
                    )
                );
                if (!(a.Tags ?? new()).SequenceEqual(b.Tags ?? new()))
                {
                    Add(
                        new SemanticChange
                        {
                            Kind = "tags",
                            Table = name,
                            Key = b.Key,
                            RecordIndex = b.RecordIndex,
                            Path = "",
                            BeforeExists = true,
                            AfterExists = true,
                            Before = JsonSerializer.SerializeToNode(a.Tags),
                            After = JsonSerializer.SerializeToNode(b.Tags),
                        }
                    );
                }
            }
            void RecordChange(string kind, InspectionRecord a, InspectionRecord b) =>
                Add(
                    new SemanticChange
                    {
                        Kind = kind,
                        Table = name,
                        Key = (b ?? a).Key,
                        RecordIndex = (b ?? a).RecordIndex,
                        Path = "",
                        BeforeExists = a != null,
                        AfterExists = b != null,
                        Before = a?.Value,
                        After = b?.Value,
                        BeforeSource = a == null ? null : Source(a, ""),
                        AfterSource = b == null ? null : Source(b, ""),
                    }
                );
        }
        result.AffectedTables = affected.ToList();
        return result;
    }

    private static Dictionary<string, InspectionTable> UniqueTables(InspectionSnapshot snapshot)
    {
        var tables = new Dictionary<string, InspectionTable>(StringComparer.Ordinal);
        foreach (var table in snapshot.Tables)
        {
            if (!tables.TryAdd(table.Name, table))
            {
                throw DataInspection.Usage($"Duplicate table '{table.Name}' in snapshot");
            }
        }

        return tables;
    }

    private static Dictionary<string, InspectionRecord> Records(InspectionTable table)
    {
        var records = new Dictionary<string, InspectionRecord>(StringComparer.Ordinal);
        if (table == null)
        {
            return records;
        }

        foreach (var record in table.Records)
        {
            string id;
            if (table.Mode == "one")
            {
                id = "singleton";
            }
            else if (table.Indexes.Count == 0)
            {
                id = "row:" + record.RecordIndex;
            }
            else
            {
                var identityFields = table.IsUnionIndex ? table.Indexes : table.Indexes.Take(1);
                var key = new JsonObject();
                foreach (var field in identityFields)
                {
                    key[field] = record.Key[field]?.DeepClone();
                }

                id = DataInspection.Canonical(key);
            }
            if (!records.TryAdd(id, record))
            {
                throw DataInspection.Usage($"Duplicate record identity in snapshot table '{table.Name}'");
            }
        }
        return records;
    }

    public static DiagnosticSource Source(InspectionRecord record, string pointer)
    {
        while (true)
        {
            if (record.Sources.TryGetValue(pointer, out var source))
            {
                return source;
            }

            if (pointer == "")
            {
                return null;
            }

            pointer = pointer[..pointer.LastIndexOf('/')];
        }
    }

    private static JsonNode Scope(InspectionSnapshot snapshot) =>
        JsonSerializer.SerializeToNode(
            new
            {
                snapshot.Scope?.Target,
                groups = snapshot.Scope?.Groups?.OrderBy(n => n, StringComparer.Ordinal),
                requestedTables = snapshot.Scope?.RequestedTables?.OrderBy(n => n, StringComparer.Ordinal),
                includeTags = snapshot.Scope?.IncludeTags?.OrderBy(n => n, StringComparer.Ordinal),
                excludeTags = snapshot.Scope?.ExcludeTags?.OrderBy(n => n, StringComparer.Ordinal),
                snapshot.Scope?.Variants,
                snapshot.Scope?.TimeZone,
                snapshot.Scope?.PathRoot,
                snapshot.Scope?.TextProvider,
                snapshot.Scope?.TextFile,
                snapshot.Scope?.TextKeyField,
                snapshot.Scope?.LanguageField,
            },
            DataInspection.JsonOptions
        );

    private static JsonNode SchemaContract(InspectionSnapshot snapshot) =>
        JsonSerializer.SerializeToNode(
            new
            {
                tables = snapshot
                    .Schema.Tables.OrderBy(t => t.FullName, StringComparer.Ordinal)
                    .Select(t => new
                    {
                        t.FullName,
                        t.ResolvedValueType,
                        t.Mode,
                        t.Indexes,
                        t.IsUnionIndex,
                        t.IsExported,
                    }),
                beans = snapshot
                    .Schema.Beans.OrderBy(b => b.FullName, StringComparer.Ordinal)
                    .Select(b => new
                    {
                        b.FullName,
                        b.Parent,
                        b.IsAbstract,
                        fields = b.Fields.Select(f => new
                        {
                            f.Name,
                            f.ResolvedType,
                            f.SelectedVariant,
                            f.IsExported,
                        }),
                    }),
                enums = snapshot
                    .Schema.Enums.OrderBy(e => e.FullName, StringComparer.Ordinal)
                    .Select(e => new
                    {
                        e.FullName,
                        e.IsFlags,
                        items = e
                            .Items.OrderBy(i => i.Name, StringComparer.Ordinal)
                            .Select(i => new { i.Name, i.Value }),
                    }),
            },
            DataInspection.JsonOptions
        );

    private static void Walk(
        JsonNode a,
        JsonNode b,
        string path,
        bool ae,
        bool be,
        Action<string, JsonNode, JsonNode, bool, bool> change
    )
    {
        if (ae == be && DataInspection.Equal(a, b))
        {
            return;
        }

        if (ae && be && a is JsonObject ao && b is JsonObject bo)
        {
            foreach (
                var key in ao.Select(p => p.Key).Union(bo.Select(p => p.Key)).OrderBy(n => n, StringComparer.Ordinal)
            )
            {
                var existsA = ao.TryGetPropertyValue(key, out var av);
                var existsB = bo.TryGetPropertyValue(key, out var bv);
                Walk(av, bv, path + "/" + DataInspection.Escape(key), existsA, existsB, change);
            }
        }
        else if (ae && be && a is JsonArray aa && b is JsonArray ba && aa.Count == ba.Count)
        {
            for (int i = 0; i < aa.Count; i++)
            {
                Walk(aa[i], ba[i], path + $"/{i}", true, true, change);
            }
        }
        else
        {
            change(path, a, b, ae, be);
        }
    }
}
