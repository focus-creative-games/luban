using System.Text.Json.Nodes;
using System.Xml;
using System.Xml.Linq;
using Luban.Defs;
using Luban.Inspection;
using Luban.Types;
using Luban.Utils;

namespace Luban.DataLoader.Builtin.Editing;

[TextDataEditor("xml")]
public sealed class XmlTextEditor : ITextDataEditor
{
    public byte[] Rewrite(byte[] original, IReadOnlyList<TextRecordMutation> mutations)
    {
        if (
            mutations.Count != 1
            || mutations[0].Origin.Collection
            || !string.IsNullOrEmpty(mutations[0].Origin.Selector)
        )
        {
            throw RecordEditor.Error(
                "unsupported_source",
                "The XML loader supports one record per file, without selectors"
            );
        }

        var mutation = mutations[0];
        if (mutation.After == null)
        {
            return null;
        }

        if (original != null && mutation.Before == null)
        {
            throw RecordEditor.Error("unsupported_source", "Cannot append to an occupied single-record XML file");
        }

        var text = new TextDocument(original);
        XDocument document;
        if (original == null)
        {
            document = new XDocument(new XElement("data"));
        }
        else
        {
            using var reader = XmlReader.Create(
                new StringReader(text.Text),
                new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }
            );
            document = XDocument.Load(reader, LoadOptions.PreserveWhitespace);
        }
        Merge(document.Root, mutation.Type, mutation.Before, mutation.After);
        // Preserve the original declaration rather than emitting a mismatched StringWriter encoding.
        var declaration = document.Declaration?.ToString();
        var output = document.ToString(SaveOptions.DisableFormatting);
        if (declaration != null)
        {
            output = declaration + text.NewLine + output;
        }

        return text.Encode(output);
    }

    private static XElement Field(XElement parent, DefField field)
    {
        foreach (var name in new[] { field.Name, field.Alias }.Where(n => !string.IsNullOrEmpty(n)))
        {
            var selected = parent
                .Elements(name)
                .FirstOrDefault(e =>
                    string.IsNullOrEmpty(field.CurrentVariantNameWithoutFieldName)
                    || e.Attribute("variant")?.Value == field.CurrentVariantNameWithoutFieldName
                );
            if (selected != null)
            {
                return selected;
            }
        }
        return null;
    }

    private static void Merge(XElement raw, TType type, JsonNode before, JsonNode after)
    {
        if (before != null && DataInspection.Equal(before, after))
        {
            return;
        }

        if (type is TBean beanType && after is JsonObject obj)
        {
            var bean = beanType.IsDynamic
                ? DataUtil.GetImplTypeByNameOrAlias(beanType.DefBean, obj["$type"]?.GetValue<string>())
                : beanType.DefBean;
            if (beanType.IsDynamic)
            {
                string discriminator =
                    raw.Attribute("type") != null ? "type"
                    : raw.Attribute("__type__") != null ? "__type__"
                    : "type";
                var previous = (before as JsonObject)?["$type"]?.GetValue<string>();
                if (previous != null && previous != bean.FullName)
                {
                    foreach (
                        var oldField in DataUtil
                            .GetImplTypeByNameOrAlias(beanType.DefBean, previous)
                            .HierarchyFields.Where(f => !bean.HierarchyFields.Any(n => n.Name == f.Name))
                    )
                    {
                        Field(raw, oldField)?.Remove();
                    }
                }

                if (raw.Attribute(discriminator) == null || previous != bean.FullName)
                {
                    raw.SetAttributeValue(discriminator, bean.FullName);
                }
            }
            foreach (var field in bean.HierarchyFields)
            {
                var a = (before as JsonObject)?[field.Name];
                var b = obj[field.Name];
                if (before != null && DataInspection.Equal(a, b))
                {
                    continue;
                }

                var element = Field(raw, field);
                if (b == null && field.CType.IsNullable)
                {
                    element?.Remove();
                    continue;
                }
                if (element == null)
                {
                    element = new XElement(field.Name);
                    if (!string.IsNullOrEmpty(field.CurrentVariantNameWithoutFieldName))
                    {
                        element.SetAttributeValue("variant", field.CurrentVariantNameWithoutFieldName);
                    }

                    raw.Add(element);
                }
                Merge(element, field.CType, a, b);
            }
        }
        else if (type is TMap map && after is JsonArray pairs)
        {
            // Replace a changed map container; preserve attributes on that field.
            raw.RemoveNodes();
            foreach (var pair in pairs.OfType<JsonArray>())
            {
                var item = new XElement("item", new XElement("key"), new XElement("value"));
                Merge(item.Element("key"), map.KeyType, null, pair[0]);
                Merge(item.Element("value"), map.ValueType, null, pair[1]);
                raw.Add(item);
            }
        }
        else if (type.ElementType != null && after is JsonArray elements)
        {
            var old = raw.Elements().ToList();
            var previous = before as JsonArray;
            if (old.Count == elements.Count && type is not TSet)
            {
                for (int i = 0; i < elements.Count; i++)
                {
                    Merge(
                        old[i],
                        type.ElementType,
                        previous != null && i < previous.Count ? previous[i] : null,
                        elements[i]
                    );
                }
            }
            else
            {
                raw.RemoveNodes();
                foreach (var value in elements)
                {
                    var element = new XElement("item");
                    Merge(element, type.ElementType, null, value);
                    raw.Add(element);
                }
            }
        }
        else
        {
            raw.Value = TextValueMapper.Scalar(after);
        }
    }
}
