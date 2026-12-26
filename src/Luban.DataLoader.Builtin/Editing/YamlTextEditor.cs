using System.Text.Json;
using System.Text.Json.Nodes;
using Luban.Inspection;
using YamlDotNet.RepresentationModel;

namespace Luban.DataLoader.Builtin.Editing;

[TextDataEditor("yml")]
[TextDataEditor("yaml")]
public sealed class YamlTextEditor : ITextDataEditor
{
    public byte[] Rewrite(byte[] original, IReadOnlyList<TextRecordMutation> mutations)
    {
        if (original == null)
        {
            var created = new TextDocument(null);
            return created.Encode(
                TextDocument.Json(JsonTextEditor.NewDocument(mutations, omitNulls: true), true) + created.NewLine
            );
        }
        var text = new TextDocument(original);
        var yaml = new YamlStream();
        yaml.Load(new StringReader(text.Text));
        if (yaml.Documents.Count != 1)
        {
            throw RecordEditor.Error("unsupported_source", "YAML editing requires a single document");
        }

        var spans = ReadSpans(text.Text);
        var ambiguousScalars = new HashSet<string>();
        JsonNode Convert(YamlNode node, string path)
        {
            if (!string.IsNullOrEmpty(node.Anchor))
            {
                throw RecordEditor.Error("unsupported_source", "YAML anchors/aliases require manual editing");
            }

            if (!string.IsNullOrEmpty(node.Tag) && !node.Tag.StartsWith("tag:yaml.org,2002:", StringComparison.Ordinal))
            {
                throw RecordEditor.Error("unsupported_source", "Custom YAML tags require manual editing");
            }

            if (node is YamlScalarNode scalar)
            {
                if (scalar.Style == YamlDotNet.Core.ScalarStyle.Plain && scalar.Value != null)
                {
                    try
                    {
                        var parsed = JsonNode.Parse(scalar.Value);
                        if (parsed is not (JsonObject or JsonArray))
                        {
                            return parsed;
                        }
                    }
                    catch (JsonException) { }
                    // Preserve uncommon YAML implicit types by refusing structural rewrites that would quote them as strings.
                    if (
                        System.Text.RegularExpressions.Regex.IsMatch(
                            scalar.Value,
                            @"^(?:[+-]?[0-9._]|[+-]?\.(?:inf|nan)$|yes$|no$|on$|off$|y$|n$|True$|False$|TRUE$|FALSE$|Null$|NULL$|~$)",
                            System.Text.RegularExpressions.RegexOptions.IgnoreCase
                        )
                    )
                    {
                        ambiguousScalars.Add(path);
                    }
                }
                return JsonValue.Create(scalar.Value);
            }
            if (node is YamlSequenceNode sequence)
            {
                var array = new JsonArray();
                for (int i = 0; i < sequence.Children.Count; i++)
                {
                    array.Add(Convert(sequence.Children[i], path + $"/{i}"));
                }

                return array;
            }
            if (node is YamlMappingNode map)
            {
                var obj = new JsonObject();
                foreach (var pair in map.Children)
                {
                    if (pair.Key is not YamlScalarNode key || key.Value == null || key.Value == "<<")
                    {
                        throw RecordEditor.Error(
                            "unsupported_source",
                            "Complex YAML keys/merge keys require manual editing"
                        );
                    }

                    obj.Add(key.Value, Convert(pair.Value, path + "/" + DataInspection.Escape(key.Value)));
                }
                return obj;
            }
            throw RecordEditor.Error("unsupported_source", "Unsupported YAML node");
        }
        var before = Convert(yaml.Documents[0].RootNode, "");
        var after = JsonTextEditor.ApplyMutations(before, mutations, omitNulls: true);
        return after == null
            ? null
            : JsonTextEditor.RewriteTree(text, before, after, spans, yaml: true, render: (node, path) =>
            {
                if (
                    node is JsonObject or JsonArray
                    && ambiguousScalars.Any(p => p == path || p.StartsWith(path + "/", StringComparison.Ordinal))
                )
                {
                    throw RecordEditor.Error(
                        "unsupported_source",
                        "A structural YAML rewrite contains uncommon implicit scalar types; edit these values manually"
                    );
                }

                return TextDocument.Json(node);
            });
    }

    private static Dictionary<string, (int, int)> ReadSpans(string text)
    {
        // This YamlDotNet edition gives container nodes End == Start; use parser end events instead.
        var spans = new Dictionary<string, (int, int)>();
        var parser = new YamlDotNet.Core.Parser(new StringReader(text));
        while (
            parser.MoveNext()
            && parser.Current is YamlDotNet.Core.Events.StreamStart or YamlDotNet.Core.Events.DocumentStart
        ) { }
        Read("");
        return spans;

        void Read(string path)
        {
            var current = parser.Current;
            int start = current.Start.Index;
            int end;
            if (current is YamlDotNet.Core.Events.Scalar)
            {
                end = current.End.Index;
                parser.MoveNext();
            }
            else if (current is YamlDotNet.Core.Events.MappingStart)
            {
                parser.MoveNext();
                while (parser.Current is not YamlDotNet.Core.Events.MappingEnd)
                {
                    if (parser.Current is not YamlDotNet.Core.Events.Scalar key)
                    {
                        throw RecordEditor.Error(
                            "unsupported_source",
                            "Complex YAML mapping keys require manual editing"
                        );
                    }

                    parser.MoveNext();
                    Read(path + "/" + DataInspection.Escape(key.Value));
                }
                end = parser.Current.End.Index;
                parser.MoveNext();
                if (end < text.Length && text[end] == '}')
                {
                    end++;
                }
            }
            else if (current is YamlDotNet.Core.Events.SequenceStart)
            {
                parser.MoveNext();
                int index = 0;
                while (parser.Current is not YamlDotNet.Core.Events.SequenceEnd)
                {
                    Read(path + $"/{index++}");
                }

                end = parser.Current.End.Index;
                parser.MoveNext();
                if (end < text.Length && text[end] == ']')
                {
                    end++;
                }
            }
            else
            {
                throw RecordEditor.Error(
                    "unsupported_source",
                    "YAML aliases and unsupported node events require manual editing"
                );
            }

            while (end > start && char.IsWhiteSpace(text[end - 1]))
            {
                end--;
            }

            spans[path] = (start, end);
        }
    }
}
