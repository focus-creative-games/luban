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
            return created.Encode(TextDocument.Json(JsonTextEditor.NewDocument(mutations, omitNulls: true), true) + created.NewLine);
        }
        var text = new TextDocument(original);
        var yaml = new YamlStream();
        yaml.Load(new StringReader(text.Text));
        if (yaml.Documents.Count != 1) throw RecordEditor.Error("unsupported_source", "YAML editing requires a single document");
        var spans = new Dictionary<string, (int, int)>();
        JsonNode Convert(YamlNode node, string path)
        {
            if (!string.IsNullOrEmpty(node.Anchor)) throw RecordEditor.Error("unsupported_source", "YAML anchors/aliases require manual editing");
            if (!string.IsNullOrEmpty(node.Tag) && !node.Tag.StartsWith("tag:yaml.org,2002:", StringComparison.Ordinal))
                throw RecordEditor.Error("unsupported_source", "Custom YAML tags require manual editing");
            int end = node.End.Index;
            while (end > node.Start.Index && char.IsWhiteSpace(text.Text[end - 1])) end--;
            spans[path] = (node.Start.Index, end);
            if (node is YamlScalarNode scalar) return JsonValue.Create(scalar.Value);
            if (node is YamlSequenceNode sequence)
            {
                var array = new JsonArray();
                for (int i = 0; i < sequence.Children.Count; i++) array.Add(Convert(sequence.Children[i], path + $"/{i}"));
                return array;
            }
            if (node is YamlMappingNode map)
            {
                var obj = new JsonObject();
                foreach (var pair in map.Children)
                {
                    if (pair.Key is not YamlScalarNode key || key.Value == null || key.Value == "<<")
                        throw RecordEditor.Error("unsupported_source", "Complex YAML keys/merge keys require manual editing");
                    obj.Add(key.Value, Convert(pair.Value, path + "/" + DataInspection.Escape(key.Value)));
                }
                return obj;
            }
            throw RecordEditor.Error("unsupported_source", "Unsupported YAML node");
        }
        var before = Convert(yaml.Documents[0].RootNode, "");
        var after = JsonTextEditor.ApplyMutations(before, mutations, omitNulls: true);
        return after == null ? null : JsonTextEditor.RewriteTree(text, before, after, spans, yaml: true);
    }
}
