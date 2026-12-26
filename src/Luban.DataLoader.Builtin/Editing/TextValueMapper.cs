using System.Globalization;
using System.Text.Json.Nodes;
using Luban.Defs;
using Luban.Inspection;
using Luban.Types;
using Luban.Utils;

namespace Luban.DataLoader.Builtin.Editing;

/// <summary>Update selected schema fields while retaining tags, aliases, unused variants and unknown members.</summary>
internal static class TextValueMapper
{
    public static string FieldName(JsonObject raw, DefField field) =>
        new[] { field.CurrentVariantNameWithFieldName, field.Name, field.Alias }.FirstOrDefault(n =>
            !string.IsNullOrEmpty(n) && raw.ContainsKey(n)
        ) ?? field.CurrentVariantNameWithFieldNameOrOrigin;

    public static JsonNode Merge(JsonNode raw, TType type, JsonNode before, JsonNode after, bool omitNulls = false)
    {
        if (before != null && DataInspection.Equal(before, after))
        {
            return raw?.DeepClone();
        }

        if (after == null)
        {
            return null;
        }

        if (type is TBean beanType && after is JsonObject obj)
        {
            var result = raw is JsonObject old ? (JsonObject)old.DeepClone() : new JsonObject();
            var bean = beanType.IsDynamic
                ? DataUtil.GetImplTypeByNameOrAlias(beanType.DefBean, obj["$type"]?.GetValue<string>())
                : beanType.DefBean;
            if (beanType.IsDynamic)
            {
                string discriminator =
                    result.ContainsKey("$type") ? "$type"
                    : result.ContainsKey("__type__") ? "__type__"
                    : "$type";
                var previous = (before as JsonObject)?["$type"]?.GetValue<string>();
                if (previous != null && previous != bean.FullName)
                {
                    var oldBean = DataUtil.GetImplTypeByNameOrAlias(beanType.DefBean, previous);
                    foreach (
                        var field in oldBean.HierarchyFields.Where(f =>
                            !bean.HierarchyFields.Any(n => n.Name == f.Name)
                        )
                    )
                    {
                        result.Remove(FieldName(result, field));
                    }
                }
                if (!result.ContainsKey(discriminator) || previous != bean.FullName)
                {
                    result[discriminator] = bean.FullName;
                }
            }
            foreach (var field in bean.HierarchyFields)
            {
                var fieldBefore = (before as JsonObject)?[field.Name];
                var fieldAfter = obj[field.Name];
                if (before != null && DataInspection.Equal(fieldBefore, fieldAfter))
                {
                    continue;
                }

                var name = FieldName(result, field);
                if (fieldAfter == null && omitNulls && field.CType.IsNullable)
                {
                    result.Remove(name);
                }
                else
                {
                    result[name] = Merge(result[name], field.CType, fieldBefore, fieldAfter, omitNulls);
                }
            }
            return result;
        }
        if (type is TMap map && after is JsonArray newPairs)
        {
            var oldPairs = raw as JsonArray ?? new();
            var indexed = oldPairs
                .OfType<JsonArray>()
                .ToDictionary(p => DataInspection.Canonical(Normalize(p[0], map.KeyType)));
            var desired = newPairs.OfType<JsonArray>().ToDictionary(p => DataInspection.Canonical(p[0]));
            var order = map.IsOrderedMap
                ? desired.Keys.ToList()
                : indexed
                    .Keys.Where(desired.ContainsKey)
                    .Concat(desired.Keys.Where(k => !indexed.ContainsKey(k)))
                    .ToList();
            var result = new JsonArray();
            foreach (var key in order)
            {
                var pair = desired[key];
                indexed.TryGetValue(key, out var old);
                var previous = (before as JsonArray)
                    ?.OfType<JsonArray>()
                    .FirstOrDefault(p => DataInspection.Equal(p[0], pair[0]));
                result.Add(
                    new JsonArray(
                        old?[0]?.DeepClone() ?? pair[0]?.DeepClone(),
                        Merge(old?[1], map.ValueType, previous?[1], pair[1], omitNulls)
                    )
                );
            }
            return result;
        }
        if (type.ElementType != null && after is JsonArray elements)
        {
            var old = raw as JsonArray;
            var previous = before as JsonArray;
            var result = new JsonArray();
            if (type is TSet)
            {
                var indexed = (old ?? new JsonArray()).ToDictionary(n =>
                    DataInspection.Canonical(Normalize(n, type.ElementType))
                );
                foreach (var value in elements)
                {
                    var key = DataInspection.Canonical(value);
                    result.Add(
                        indexed.TryGetValue(key, out var original)
                            ? original?.DeepClone()
                            : Merge(null, type.ElementType, null, value, omitNulls)
                    );
                }
            }
            else
            {
                for (int i = 0; i < elements.Count; i++)
                {
                    result.Add(
                        Merge(
                            old != null && i < old.Count ? old[i] : null,
                            type.ElementType,
                            previous != null && i < previous.Count ? previous[i] : null,
                            elements[i],
                            omitNulls
                        )
                    );
                }
            }

            return result;
        }
        return after.DeepClone();
    }

    private static JsonNode Normalize(JsonNode raw, TType type)
    {
        if (raw == null)
        {
            return null;
        }

        var text = raw is JsonValue v && v.TryGetValue<string>(out var str) ? str : raw.ToJsonString();
        return type switch
        {
            TEnum e => JsonValue.Create(e.DefEnum.GetValueByNameOrAlias(text)),
            TBool => JsonValue.Create(DataUtil.ParseBool(text)),
            TByte or TShort or TInt or TLong => JsonValue.Create(long.Parse(text, CultureInfo.InvariantCulture)),
            TFloat or TDouble => JsonValue.Create(double.Parse(text, CultureInfo.InvariantCulture)),
            TString or TDateTime => JsonValue.Create(text),
            _ => raw.DeepClone(),
        };
    }

    public static string Scalar(JsonNode node) =>
        node is JsonValue v && v.TryGetValue<string>(out var str) ? str : node?.ToJsonString() ?? "";
}
