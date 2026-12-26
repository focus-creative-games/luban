using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Luban.Datas;
using Luban.Defs;
using Luban.Diagnostics;
using Luban.Schema;
using Luban.Types;

namespace Luban.Inspection;

public sealed class DataFilter
{
    public string Path { get; set; }
    public string Op { get; set; } = "eq";
    public JsonNode Value { get; set; }
}

public sealed class DataQuery
{
    public string Table { get; set; }
    public JsonNode Key { get; set; }
    public int? RecordIndex { get; set; }
    public List<DataFilter> Filters { get; set; } = new();
    public List<string> Fields { get; set; } = new();
    public int Offset { get; set; }
    public int Limit { get; set; } = 100;
}

public sealed class InspectionRecord
{
    public JsonObject Key { get; set; }
    public int RecordIndex { get; set; }
    public JsonNode Value { get; set; }
    public List<string> Tags { get; set; }
    public RecordOrigin Origin { get; set; }
    public Dictionary<string, DiagnosticSource> Sources { get; set; } = new(StringComparer.Ordinal);
}

public sealed class InspectionTable
{
    public string Name { get; set; }
    public string Mode { get; set; }
    public List<string> Indexes { get; set; }
    public bool IsUnionIndex { get; set; }
    public List<InspectionRecord> Records { get; set; } = new();
}

public sealed class InspectionSnapshot
{
    public int Version { get; set; } = 1;
    public string Representation { get; set; } =
        "parsed-before-l10n; enums=numbers; maps=key-value-pairs; sets=canonical-order";
    public SchemaJsonDocument Schema { get; set; }
    public ValidationScope Scope { get; set; }
    public List<InspectionTable> Tables { get; set; } = new();
    public List<ReferenceOccurrence> References { get; set; } = new();
}

public sealed class QueryPage
{
    public string Table { get; set; }
    public int Total { get; set; }
    public int Offset { get; set; }
    public int Limit { get; set; }
    public bool HasMore { get; set; }
    public List<InspectionRecord> Records { get; set; }
}

public static class DataInspection
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    static DataInspection()
    {
        JsonOptions.MakeReadOnly(populateMissingResolver: true);
    }

    public static InspectionSnapshot Capture(GenerationContext ctx, ValidationScope scope = null)
    {
        var snapshot = new InspectionSnapshot
        {
            Schema = SchemaJsonExporter.Build(ctx, true),
            Scope = scope?.Snapshot(),
            Tables = ctx
                .Tables.OrderBy(t => t.FullName, StringComparer.Ordinal)
                .Select(t => new InspectionTable
                {
                    Name = t.FullName,
                    Mode = t.Mode.ToString().ToLowerInvariant(),
                    IsUnionIndex = t.IsUnionIndex,
                    Indexes = t.IndexList.Select(i => i.IndexField.Name).ToList(),
                    Records = ctx.GetTableAllDataList(t).Select(r => Capture(t, r)).ToList(),
                })
                .ToList(),
        };
        snapshot.References = ReferenceInspection.Capture(ctx);
        return snapshot;
    }

    private static InspectionRecord Capture(DefTable table, Record record)
    {
        var result = new InspectionRecord
        {
            Key = Key(table, record),
            RecordIndex = record.AutoIndex,
            Tags = record.Tags?.ToList(),
            Origin = record.Origin,
        };
        result.Value = Encode(table.ValueTType, record.Data, "", "", (pointer, path) =>
            result.Sources[pointer] = record.GetSource(path)
        );
        return result;
    }

    public static JsonObject Key(DefTable table, Record record)
    {
        var key = new JsonObject();
        foreach (var index in table.IndexList)
        {
            key[index.IndexField.Name] = JsonSerializer.SerializeToNode(
                ValidationSession.Value(record.Data.Fields[index.IndexFieldIdIndex])
            );
        }

        return key;
    }

    /// <summary>A round-trippable representation accepted by the built-in JSON data loader.</summary>
    public static JsonNode Encode(
        TType type,
        DType value,
        string pointer = "",
        string path = "",
        Action<string, string> source = null,
        Action<string, string, TType, DType> inspect = null
    )
    {
        source?.Invoke(pointer, path);
        inspect?.Invoke(pointer, path, type, value);
        if (value == null)
        {
            return null;
        }

        if (value is DBean bean)
        {
            var obj = new JsonObject();
            if (((TBean)type).IsDynamic)
            {
                obj["$type"] = bean.ImplType.FullName;
            }

            foreach (var f in bean.ImplType.HierarchyFields)
            {
                obj[f.Name] = Encode(
                    f.CType,
                    bean.GetField(f.Name),
                    pointer + "/" + Escape(f.Name),
                    string.IsNullOrEmpty(path) ? f.Name : path + "." + f.Name,
                    source,
                    inspect
                );
            }

            return obj;
        }
        if (value is DMap map)
        {
            var mt = (TMap)type;
            var entries = map.DataMap.Select(p => (p.Key, p.Value, Encoded: Encode(mt.KeyType, p.Key))).ToList();
            if (!mt.IsOrderedMap)
            {
                entries.Sort((a, b) => StringComparer.Ordinal.Compare(Canonical(a.Encoded), Canonical(b.Encoded)));
            }

            var array = new JsonArray();
            for (int i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                var keyPath = path + "[" + Canonical(entry.Encoded) + "]";
                array.Add(
                    new JsonArray(
                        Encode(mt.KeyType, entry.Key, $"{pointer}/{i}/0", keyPath + ".$key", source, inspect),
                        Encode(mt.ValueType, entry.Value, $"{pointer}/{i}/1", keyPath, source, inspect)
                    )
                );
            }
            return array;
        }
        var values = value switch
        {
            DList l => l.Datas,
            DArray a => a.Datas,
            DSet s => s.Datas,
            _ => null,
        };
        if (values != null)
        {
            var encoded = values
                .Select((v, i) => (Value: v, Index: i, Encoded: value is DSet ? Encode(type.ElementType, v) : null))
                .ToList();
            if (value is DSet)
            {
                encoded.Sort((a, b) => StringComparer.Ordinal.Compare(Canonical(a.Encoded), Canonical(b.Encoded)));
            }

            var array = new JsonArray();
            for (int i = 0; i < encoded.Count; i++)
            {
                array.Add(
                    Encode(
                        type.ElementType,
                        encoded[i].Value,
                        $"{pointer}/{i}",
                        path + $"[{encoded[i].Index}]",
                        source,
                        inspect
                    )
                );
            }

            return array;
        }
        return JsonSerializer.SerializeToNode(ValidationSession.Value(value));
    }

    public static QueryPage Query(InspectionSnapshot snapshot, DataQuery query)
    {
        if (query == null)
        {
            throw Usage("query is required");
        }

        if (query.Offset < 0 || query.RecordIndex < 0 || query.Limit is < 1 or > 1000)
        {
            throw Usage("offset/recordIndex must be nonnegative; limit must be 1..1000");
        }

        var table = Table(snapshot, query.Table);
        ValidateKey(table, query.Key);
        var filters = query.Filters ?? new();
        foreach (var filter in filters)
        {
            if (filter == null)
            {
                throw Usage("A filter cannot be null");
            }

            ValidatePointer(filter.Path);
            if (filter.Op is not ("eq" or "ne" or "lt" or "le" or "gt" or "ge" or "contains" or "in"))
            {
                throw Usage($"Unknown filter operator '{filter.Op}'");
            }

            if (filter.Op == "in" && filter.Value is not JsonArray)
            {
                throw Usage("in requires an array value");
            }
        }
        foreach (var field in query.Fields ?? new())
        {
            ValidatePointer(field);
        }

        var matches = table
            .Records.Where(r =>
                MatchesKey(table, r, query.Key)
                && (!query.RecordIndex.HasValue || r.RecordIndex == query.RecordIndex)
                && filters.All(f => Match(r.Value, f))
            )
            .ToList();
        var records = matches.Skip(query.Offset).Take(query.Limit).Select(r => Project(r, query.Fields)).ToList();
        return new QueryPage
        {
            Table = table.Name,
            Total = matches.Count,
            Offset = query.Offset,
            Limit = query.Limit,
            HasMore = query.Offset + records.Count < matches.Count,
            Records = records,
        };
    }

    public static InspectionTable Table(InspectionSnapshot snapshot, string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw Usage("table is required");
        }

        var exact = snapshot.Tables.FirstOrDefault(t => t.Name == name);
        if (exact != null)
        {
            return exact;
        }

        var candidates = snapshot.Tables.Where(t => t.Name.Split('.').Last() == name).ToList();
        if (candidates.Count != 1)
        {
            throw Usage($"Table '{name}' is missing or ambiguous; use its exact full name");
        }

        return candidates[0];
    }

    public static bool MatchesKey(InspectionTable table, InspectionRecord record, JsonNode key)
    {
        ValidateKey(table, key);
        if (key == null)
        {
            return true;
        }

        if (key is JsonObject obj)
        {
            return obj.All(p => Equal(record.Key[p.Key], p.Value));
        }
        return Equal(record.Key[table.Indexes[0]], key);
    }

    public static void ValidateKey(InspectionTable table, JsonNode key)
    {
        if (key == null)
        {
            return;
        }

        if (table.Indexes.Count == 0)
        {
            throw Usage("This table has no index; use recordIndex");
        }

        if (key is JsonObject obj)
        {
            if (obj.Count == 0 || obj.Any(p => !table.Indexes.Contains(p.Key)))
            {
                throw Usage("key must contain known index fields");
            }
        }
        else if (table.Indexes.Count != 1)
        {
            throw Usage("Multiple indexes require an object key");
        }
    }

    private static InspectionRecord Project(InspectionRecord record, List<string> fields)
    {
        if (fields == null || fields.Count == 0)
        {
            return record;
        }

        var value = new JsonObject();
        var sources = new Dictionary<string, DiagnosticSource>();
        foreach (var field in fields)
        {
            if (!TryGet(record.Value, field, out var selected))
            {
                throw Usage($"Field pointer '{field}' does not exist");
            }

            value[field] = selected?.DeepClone();
            foreach (
                var source in record.Sources.Where(p =>
                    p.Key == field || p.Key.StartsWith(field + "/", StringComparison.Ordinal)
                )
            )
            {
                sources[source.Key] = source.Value;
            }
        }
        return new InspectionRecord
        {
            Key = record.Key,
            RecordIndex = record.RecordIndex,
            Tags = record.Tags,
            Value = value,
            Sources = sources,
        };
    }

    private static bool Match(JsonNode value, DataFilter filter)
    {
        if (!TryGet(value, filter.Path, out var actual))
        {
            return false;
        }

        if (filter.Op == "eq")
        {
            return Equal(actual, filter.Value);
        }

        if (filter.Op == "ne")
        {
            return !Equal(actual, filter.Value);
        }

        if (filter.Op == "in")
        {
            return ((JsonArray)filter.Value).Any(v => Equal(actual, v));
        }

        if (filter.Op == "contains")
        {
            return actual is JsonArray a
                ? a.Any(v => Equal(v, filter.Value))
                : actual is JsonValue v
                    && v.TryGetValue<string>(out var str)
                    && filter.Value is JsonValue f
                    && f.TryGetValue<string>(out var term)
                    && str.Contains(term, StringComparison.Ordinal);
        }

        if (actual == null || filter.Value == null)
        {
            return false;
        }

        if (
            !decimal.TryParse(actual.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var left)
            || !decimal.TryParse(
                filter.Value.ToJsonString(),
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out var right
            )
        )
        {
            return false;
        }

        return filter.Op switch
        {
            "lt" => left < right,
            "le" => left <= right,
            "gt" => left > right,
            "ge" => left >= right,
            _ => false,
        };
    }

    public static bool TryGet(JsonNode root, string pointer, out JsonNode value)
    {
        ValidatePointer(pointer);
        value = root;
        if (pointer == "")
        {
            return true;
        }

        foreach (var token in Tokens(pointer))
        {
            if (value is JsonObject obj && obj.TryGetPropertyValue(token, out var next))
            {
                value = next;
            }
            else if (value is JsonArray array && int.TryParse(token, out var i) && i >= 0 && i < array.Count)
            {
                value = array[i];
            }
            else
            {
                value = null;
                return false;
            }
        }
        return true;
    }

    public static string Escape(string name) => name.Replace("~", "~0").Replace("/", "~1");

    public static string[] Tokens(string pointer) =>
        pointer == ""
            ? Array.Empty<string>()
            : pointer[1..].Split('/').Select(t => t.Replace("~1", "/").Replace("~0", "~")).ToArray();

    public static void ValidatePointer(string pointer)
    {
        if (
            pointer == null
            || (pointer != "" && !pointer.StartsWith('/'))
            || System.Text.RegularExpressions.Regex.IsMatch(pointer ?? "", "~(?![01])")
        )
        {
            throw Usage(
                "Field paths must be JSON Pointers, e.g. /rewards/0/count; empty string selects the whole record"
            );
        }
    }

    public static string Canonical(JsonNode node)
    {
        if (node is JsonObject obj)
        {
            return "{"
                + string.Join(
                    ",",
                    obj.OrderBy(p => p.Key, StringComparer.Ordinal)
                        .Select(p => JsonSerializer.Serialize(p.Key) + ":" + Canonical(p.Value))
                )
                + "}";
        }

        if (node is JsonArray array)
        {
            return "[" + string.Join(",", array.Select(Canonical)) + "]";
        }

        if (
            node is JsonValue
            && decimal.TryParse(node.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
        )
        {
            return number.ToString("G29", CultureInfo.InvariantCulture);
        }

        return node?.ToJsonString() ?? "null";
    }

    public static bool Equal(JsonNode a, JsonNode b) => Canonical(a) == Canonical(b);

    public static LubanException Usage(string message) =>
        new("error.cli.usage", message)
        {
            Diagnostic = new DiagnosticItem
            {
                Category = "cli",
                Code = "error.cli.usage",
                Message = message,
            },
        };
}
