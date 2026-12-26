using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Luban.Inspection;

namespace Luban.DataLoader.Builtin.Editing;

internal sealed class TextDocument
{
    public string Text { get; }
    public string NewLine => Text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
    private readonly Encoding _encoding;
    private readonly byte[] _preamble;

    public TextDocument(byte[] bytes)
    {
        bytes ??= Array.Empty<byte>();
        if (bytes.AsSpan().StartsWith(new byte[] { 0xff, 0xfe }))
        {
            _encoding = new UnicodeEncoding(false, false, true);
            _preamble = new byte[] { 0xff, 0xfe };
        }
        else if (bytes.AsSpan().StartsWith(new byte[] { 0xfe, 0xff }))
        {
            _encoding = new UnicodeEncoding(true, false, true);
            _preamble = new byte[] { 0xfe, 0xff };
        }
        else
        {
            _encoding = new UTF8Encoding(false, true);
            _preamble = bytes.AsSpan().StartsWith(new byte[] { 0xef, 0xbb, 0xbf })
                ? new byte[] { 0xef, 0xbb, 0xbf }
                : Array.Empty<byte>();
        }
        try
        {
            Text = _encoding.GetString(bytes, _preamble.Length, bytes.Length - _preamble.Length);
        }
        catch (DecoderFallbackException)
        {
            throw RecordEditor.Error(
                "unsupported_encoding",
                "Text editing supports UTF-8 and BOM-marked UTF-16; source encoding was not recognized"
            );
        }
    }

    public byte[] Encode(string text) => _preamble.Concat(_encoding.GetBytes(text)).ToArray();

    public static string Json(JsonNode value, bool indented = false) =>
        value?.ToJsonString(
            new JsonSerializerOptions
            {
                WriteIndented = indented,
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            }
        ) ?? "null";

    public byte[] Patch(IReadOnlyList<(int Start, int End, string Value)> edits)
    {
        var ordered = edits.OrderBy(e => e.Start).ToList();
        for (int i = 1; i < ordered.Count; i++)
        {
            if (ordered[i].Start < ordered[i - 1].End)
            {
                throw RecordEditor.Error("overlapping_edits", "Source changes overlap; no files were saved");
            }
        }

        var result = new StringBuilder(Text);
        foreach (var edit in ordered.AsEnumerable().Reverse())
        {
            result.Remove(edit.Start, edit.End - edit.Start).Insert(edit.Start, edit.Value);
        }

        return Encode(result.ToString());
    }
}
