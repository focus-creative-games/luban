using Luban.DataLoader.Builtin.Excel;
using Luban.Defs;
using Luban.Diagnostics;
using Luban.Inspection;
using Luban.Types;

namespace Luban.DataLoader.Builtin.Editing;

[TextDataEditor("csv")]
[TextDataEditor("tsv")]
public sealed class CsvTextEditor : ITextDataEditor
{
    private readonly MessageCatalog _messages;

    public CsvTextEditor()
        : this(MessageCatalog.English) { }

    public CsvTextEditor(MessageCatalog messages)
    {
        _messages = messages;
    }

    private sealed record CsvCell(string Value, int Start, int End);

    private sealed record CsvRow(List<CsvCell> Cells, int Start, int End);

    public byte[] Rewrite(byte[] original, IReadOnlyList<TextRecordMutation> mutations)
    {
        if (original == null)
        {
            throw RecordEditor.Error(
                "unsupported_source",
                "Add CSV/TSV records to an existing file with a valid header"
            );
        }

        var text = new TextDocument(original);
        var file = mutations[0].Origin.File;
        var separators = Path.GetExtension(file).Equals(".tsv", StringComparison.OrdinalIgnoreCase)
            ? new[] { '\t' }
            : new[] { ',', ';', '\t', '|', '#' };
        var parsed = separators
            .Select(separator => (separator, rows: TryParse(text.Text, separator)))
            .Where(p => p.rows != null && p.rows.Any(r => r.Cells.Count > 1 && r.Cells[0].Value is "##" or "##var"))
            .OrderByDescending(p => p.rows.Max(r => r.Cells.Count))
            .ToList();
        if (parsed.Count == 0)
        {
            throw RecordEditor.Error("unsupported_source", "CSV/TSV editing requires a horizontal ## / ##var header");
        }

        var (delimiter, rows) = parsed[0];
        RawSheet sheet;
        using (var stream = new MemoryStream(original))
        {
            sheet = SheetLoadUtil.LoadRawSheets(file, mutations[0].Origin.Selector, stream, _messages).Single();
        }

        if (sheet.Title.HierarchyMultiRows)
        {
            throw RecordEditor.Error("unsupported_source", "Multi-row CSV/TSV records require manual editing");
        }

        var edits = new List<(int, int, string)>();
        var appended = new List<string>();
        foreach (var mutation in mutations)
        {
            if (!mutation.Origin.Collection || mutation.Type.IsDynamic)
            {
                throw RecordEditor.Error("unsupported_source", "CSV/TSV editing requires fixed record types");
            }

            if (mutation.After == null)
            {
                var row = Row(mutation.Origin.Index);
                edits.Add((row.Start, row.End, ""));
                continue;
            }
            var added = mutation.Before == null;
            var current = added ? null : Row(mutation.Origin.Index);
            var values = Enumerable.Repeat("", sheet.Title.ToIndex + 1).ToArray();
            foreach (var field in mutation.Type.DefBean.HierarchyFields)
            {
                var before = mutation.Before?[field.Name];
                var after = mutation.After[field.Name];
                if (!added && DataInspection.Equal(before, after))
                {
                    continue;
                }

                if (field.CType is TBean || field.CType.IsCollection)
                {
                    throw RecordEditor.Error(
                        "unsupported_source",
                        "CSV/TSV writes currently support scalar fields; complex cells require manual editing"
                    );
                }

                var title = Column(sheet.Title, field);
                if (title == null || title.HasSubTitle || title.FromIndex != title.ToIndex)
                {
                    throw RecordEditor.Error(
                        "unsupported_source",
                        $"CSV/TSV column for '{field.Name}' is missing or complex"
                    );
                }

                var value = Escape(TextValueMapper.Scalar(after), delimiter);
                if (added)
                {
                    values[title.FromIndex] = value;
                }
                else if (title.FromIndex < current.Cells.Count)
                {
                    var cell = current.Cells[title.FromIndex];
                    edits.Add((cell.Start, cell.End, value));
                }
                else
                {
                    throw RecordEditor.Error(
                        "unsupported_source",
                        "A changed CSV/TSV row has missing trailing columns"
                    );
                }
            }
            if (added)
            {
                appended.Add(string.Join(delimiter, values));
            }
        }
        if (appended.Count > 0)
        {
            var prefix =
                text.Text.Length > 0 && !text.Text.EndsWith('\n') && !text.Text.EndsWith('\r') ? text.NewLine : "";
            edits.Add(
                (text.Text.Length, text.Text.Length, prefix + string.Join(text.NewLine, appended) + text.NewLine)
            );
        }
        return text.Patch(edits);

        CsvRow Row(int index) =>
            index >= 0 && index < rows.Count
                ? rows[index]
                : throw RecordEditor.Error("source_conflict", "CSV/TSV record address no longer exists");
    }

    private static Title Column(Title root, DefField field)
    {
        foreach (
            var name in new[] { field.CurrentVariantNameWithFieldName, field.Name, field.Alias }.Where(n =>
                !string.IsNullOrEmpty(n)
            )
        )
        {
            if (root.SubTitles.TryGetValue(name, out var title))
            {
                return title;
            }
        }

        return null;
    }

    private static string Escape(string value, char separator) =>
        value.IndexOfAny(new[] { separator, '"', '\r', '\n' }) >= 0 ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;

    private static List<CsvRow> TryParse(string text, char separator)
    {
        try
        {
            return Parse(text, separator);
        }
        catch (Luban.Diagnostics.LubanException)
        {
            return null;
        }
    }

    private static List<CsvRow> Parse(string text, char separator)
    {
        var rows = new List<CsvRow>();
        int position = 0;
        while (position < text.Length)
        {
            int rowStart = position;
            var cells = new List<CsvCell>();
            while (true)
            {
                int start = position;
                var value = new System.Text.StringBuilder();
                if (position < text.Length && text[position] == '"')
                {
                    position++;
                    bool closed = false;
                    while (position < text.Length)
                    {
                        char c = text[position++];
                        if (c != '"')
                        {
                            value.Append(c);
                        }
                        else if (position < text.Length && text[position] == '"')
                        {
                            value.Append('"');
                            position++;
                        }
                        else
                        {
                            closed = true;
                            break;
                        }
                    }
                    if (!closed)
                    {
                        throw RecordEditor.Error("unsupported_source", "Unterminated CSV/TSV quoted cell");
                    }

                    if (position < text.Length && text[position] != separator && text[position] is not ('\r' or '\n'))
                    {
                        throw RecordEditor.Error("unsupported_source", "Unexpected text after CSV/TSV quote");
                    }
                }
                else
                {
                    while (
                        position < text.Length && text[position] != separator && text[position] is not ('\r' or '\n')
                    )
                    {
                        value.Append(text[position++]);
                    }
                }

                cells.Add(new CsvCell(value.ToString(), start, position));
                if (position < text.Length && text[position] == separator)
                {
                    position++;
                    continue;
                }
                if (position < text.Length && text[position] == '\r')
                {
                    position++;
                }

                if (position < text.Length && text[position] == '\n')
                {
                    position++;
                }

                rows.Add(new CsvRow(cells, rowStart, position));
                break;
            }
        }
        return rows;
    }
}
