using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Luban.Inspection;

namespace Luban.DataLoader.Builtin.Editing;

[TextDataEditor("json")]
public sealed class JsonTextEditor : ITextDataEditor
{
    public byte[] Rewrite(byte[] original, IReadOnlyList<TextRecordMutation> mutations)
    {
        var text = new TextDocument(original);
        if (original == null)
        {
            if (mutations.Any(m => m.Before != null))
            {
                throw RecordEditor.Error("missing_source", "Source file is missing");
            }

            var node = NewDocument(mutations);
            return text.Encode(TextDocument.Json(node, true) + text.NewLine);
        }
        var before = JsonNode.Parse(
            text.Text,
            documentOptions: new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true,
            }
        );
        var after = ApplyMutations(before, mutations);
        return after == null ? null : RewriteTree(text, before, after, JsonSpans(text.Text));
    }

    internal static JsonNode NewDocument(IReadOnlyList<TextRecordMutation> mutations, bool omitNulls = false)
    {
        var multi = mutations[0].Origin.Collection;
        if (!multi && mutations.Count != 1)
        {
            throw RecordEditor.Error("unsupported_source", "A single-record file accepts one addition");
        }

        JsonNode node = multi
            ? new JsonArray(
                mutations.Select(m => TextValueMapper.Merge(null, m.Type, null, m.After, omitNulls)).ToArray()
            )
            : TextValueMapper.Merge(null, mutations[0].Type, null, mutations[0].After, omitNulls);
        return Wrap(node, mutations[0].Origin.Selector);
    }

    internal static JsonNode ApplyMutations(
        JsonNode before,
        IReadOnlyList<TextRecordMutation> mutations,
        bool omitNulls = false
    )
    {
        var after = before.DeepClone();
        foreach (var group in mutations.GroupBy(m => (m.Origin.Selector, m.Origin.Collection)))
        {
            var selected = Select(after, group.Key.Selector);
            if (group.Key.Collection)
            {
                if (selected is not JsonArray array)
                {
                    throw RecordEditor.Error("unsupported_source", "Multi-record JSON requires an array");
                }

                var existing = array.ToList();
                foreach (var mutation in group.Where(m => m.Before != null))
                {
                    if (mutation.Origin.Index < 0 || mutation.Origin.Index >= existing.Count)
                    {
                        throw RecordEditor.Error("source_conflict", "JSON record address no longer exists");
                    }

                    var raw = existing[mutation.Origin.Index];
                    int index = array.IndexOf(raw);
                    if (index < 0)
                    {
                        throw RecordEditor.Error(
                            "overlapping_edits",
                            "A JSON record was selected through overlapping inputs"
                        );
                    }

                    if (mutation.After == null)
                    {
                        array.RemoveAt(index);
                    }
                    else
                    {
                        array[index] = TextValueMapper.Merge(
                            raw,
                            mutation.Type,
                            mutation.Before,
                            mutation.After,
                            omitNulls
                        );
                    }
                }
                foreach (var addition in group.Where(m => m.Before == null))
                {
                    array.Add(TextValueMapper.Merge(null, addition.Type, null, addition.After, omitNulls));
                }
            }
            else
            {
                if (group.Count() != 1)
                {
                    throw RecordEditor.Error("overlapping_edits", "A single-record source was selected more than once");
                }

                var mutation = group.Single();
                if (mutation.Before == null)
                {
                    throw RecordEditor.Error(
                        "unsupported_source",
                        "Cannot append to an occupied single-record JSON source"
                    );
                }

                if (mutation.After == null && string.IsNullOrEmpty(mutation.Origin.Selector))
                {
                    return null;
                }

                if (mutation.After == null)
                {
                    throw RecordEditor.Error(
                        "unsupported_source",
                        "Cannot remove a singleton subdocument required by its input selector"
                    );
                }

                var merged = TextValueMapper.Merge(selected, mutation.Type, mutation.Before, mutation.After, omitNulls);
                Set(ref after, mutation.Origin.Selector, merged);
            }
        }
        return after;
    }

    internal static JsonNode Select(JsonNode root, string selector)
    {
        var path = SelectorPath(selector);
        if (string.IsNullOrEmpty(path))
        {
            return root;
        }

        foreach (var field in path.Split('.'))
        {
            root = root?[field]
                ?? throw RecordEditor.Error("source_conflict", $"Input selector '{selector}' no longer exists");
        }

        return root;
    }

    private static void Set(ref JsonNode root, string selector, JsonNode value)
    {
        var path = SelectorPath(selector);
        if (string.IsNullOrEmpty(path))
        {
            root = value;
            return;
        }
        var parts = path.Split('.');
        var parent = root;
        foreach (var field in parts.SkipLast(1))
        {
            parent = parent[field];
        }

        parent[parts[^1]] = value;
    }

    private static JsonNode Wrap(JsonNode node, string selector)
    {
        var path = SelectorPath(selector);
        if (!string.IsNullOrEmpty(path))
        {
            foreach (var part in path.Split('.').Reverse())
            {
                node = new JsonObject { [part] = node };
            }
        }

        return node;
    }

    private static string SelectorPath(string selector) => selector?.StartsWith('*') == true ? selector[1..] : selector;

    internal static byte[] RewriteTree(
        TextDocument text,
        JsonNode before,
        JsonNode after,
        Dictionary<string, (int Start, int End)> spans,
        bool yaml = false,
        Func<JsonNode, string, string> render = null
    )
    {
        var edits = new List<(int, int, string)>();
        void Diff(JsonNode a, JsonNode b, string pointer)
        {
            if (DataInspection.Equal(a, b))
            {
                return;
            }

            if (
                a is JsonObject ao
                && b is JsonObject bo
                && ao.Select(p => p.Key).Order().SequenceEqual(bo.Select(p => p.Key).Order())
            )
            {
                foreach (var pair in ao)
                {
                    Diff(pair.Value, bo[pair.Key], pointer + "/" + DataInspection.Escape(pair.Key));
                }

                return;
            }
            if (a is JsonArray aa && b is JsonArray ba && aa.Count == ba.Count)
            {
                for (int i = 0; i < aa.Count; i++)
                {
                    Diff(aa[i], ba[i], pointer + $"/{i}");
                }
                return;
            }
            if (!spans.TryGetValue(pointer, out var span))
            {
                throw RecordEditor.Error("unsupported_source", "Source structure cannot be located reliably");
            }

            var value =
                render != null
                    ? render(b, pointer)
                    : TextDocument.Json(b, !yaml && text.Text[span.Start..span.End].Contains('\n'));
            var lineStart = text.Text.LastIndexOf('\n', Math.Max(0, span.Start - 1)) + 1;
            var indent = new string(text.Text[lineStart..span.Start].TakeWhile(c => c is ' ' or '\t').ToArray());
            value = value.Replace("\n", text.NewLine + indent, StringComparison.Ordinal);
            edits.Add((span.Start, span.End, value));
        }
        Diff(before, after, "");
        return text.Patch(edits);
    }

    private static Dictionary<string, (int, int)> JsonSpans(string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        var spans = new Dictionary<string, (int, int)>();
        var reader = new Utf8JsonReader(
            bytes,
            new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }
        );
        reader.Read();
        Read(ref reader, "");
        void Read(ref Utf8JsonReader current, string pointer)
        {
            var start = checked((int)current.TokenStartIndex);
            if (current.TokenType == JsonTokenType.StartObject)
            {
                while (current.Read() && current.TokenType != JsonTokenType.EndObject)
                {
                    var key = current.GetString();
                    current.Read();
                    Read(ref current, pointer + "/" + DataInspection.Escape(key));
                }
            }
            else if (current.TokenType == JsonTokenType.StartArray)
            {
                int index = 0;
                while (current.Read() && current.TokenType != JsonTokenType.EndArray)
                {
                    Read(ref current, pointer + $"/{index++}");
                }
            }
            spans[pointer] = (
                Encoding.UTF8.GetCharCount(bytes.AsSpan(0, start)),
                Encoding.UTF8.GetCharCount(bytes.AsSpan(0, checked((int)current.BytesConsumed)))
            );
        }
        return spans;
    }
}
