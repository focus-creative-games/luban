// Copyright 2025 Code Philosophy
//
// Permission is hereby granted, free of charge, to any person obtaining a copy
// of this software and associated documentation files (the "Software"), to deal
// in the Software without restriction, including without limitation the rights
// to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
// copies of the Software, and to permit persons to whom the Software is
// furnished to do so, subject to the following conditions:
//
// The above copyright notice and this permission notice shall be included in all
// copies or substantial portions of the Software.
//
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
// AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
// SOFTWARE.

using Luban.DataLoader.Builtin.DataVisitors;
using Luban.Datas;
using Luban.Defs;
using Luban.Diagnostics;
using Luban.Types;
using Luban.Utils;

namespace Luban.DataLoader.Builtin.Excel;

[DataLoader("xls")]
[DataLoader("xlsx")]
[DataLoader("xlsm")]
[DataLoader("xlm")]
[DataLoader("csv")]
[DataLoader("tsv")]
public class ExcelRowColumnDataSource : DataLoaderBase
{
    private readonly MessageCatalog _messages;

    public ExcelRowColumnDataSource()
        : this(MessageCatalog.English) { }

    public ExcelRowColumnDataSource(MessageCatalog messages)
    {
        _messages = messages;
    }

    private static readonly NLog.Logger s_logger = NLog.LogManager.GetCurrentClassLogger();

    private readonly List<RowColumnSheet> _sheets = new();

    public override void Load(string rawUrl, string sheetName, Stream stream)
    {
        s_logger.Trace("{} {}", rawUrl, sheetName);
        RawUrl = rawUrl;

        foreach (RawSheet rawSheet in SheetLoadUtil.LoadRawSheets(rawUrl, sheetName, stream, _messages))
        {
            var sheet = new RowColumnSheet(rawUrl, rawSheet.SheetName);
            sheet.Load(rawSheet);
            _sheets.Add(sheet);
        }

        if (_sheets.Count == 0)
        {
            if (!string.IsNullOrWhiteSpace(sheetName))
            {
                throw new LubanException("error.excel.sheet_not_found", rawUrl, sheetName);
            }
            else
            {
                throw new LubanException("error.excel.no_valid_sheet", rawUrl);
            }
        }
    }

    public RawSheetTableDefInfo LoadTableDefInfo(string rawUrl, string sheetName, Stream stream)
    {
        return SheetLoadUtil.LoadSheetTableDefInfo(rawUrl, sheetName, stream, _messages);
    }

    public override List<Record> ReadMulti(TBean type)
    {
        var datas = new List<Record>();
        foreach (var sheet in _sheets)
        {
            try
            {
                foreach (var r in sheet.GetRows())
                {
                    TitleRow row = r.Row;
                    string tagStr = r.Tag;
                    if (DataUtil.IsIgnoreTag(tagStr))
                    {
                        continue;
                    }
                    var data = (DBean)type.Apply(SheetDataCreator.Ins, sheet, row);
                    var record = new Record(data, sheet.UrlWithParams, DataUtil.ParseTags(tagStr))
                    {
                        SourceFile = RawUrl,
                        SourceSheet = sheet.SheetName,
                    };
                    CaptureLocations(record, row, "", data);
                    var sourceCell = record.GetSource().Cell;
                    var sourceRow = System.Text.RegularExpressions.Regex.Match(sourceCell ?? "", "[0-9]+$");
                    if (sourceRow.Success)
                    {
                        record.SourceRecordIndex = int.Parse(sourceRow.Value) - 1;
                    }

                    datas.Add(record);
                }
            }
            catch (DataCreateException dce)
            {
                dce.OriginDataLocation = sheet.UrlWithParams;
                throw;
            }
            catch (Exception e)
            {
                throw new LubanException(e, "error.excel.sheet_error", sheet.SheetName);
            }
        }
        return datas;
    }

    public override Record ReadOne(TBean type)
    {
        throw new LubanException("error.excel.singleton_unsupported");
    }

    private static void CaptureLocations(Record record, TitleRow row, string path, DType data)
    {
        // A compound/sep value can only be located to its containing cell, not invented subcells.
        var match = System.Text.RegularExpressions.Regex.Match(row.Location ?? "", @"^\[([A-Z]+[0-9]+)\]");
        if (match.Success)
        {
            record.Locations[path] = new DiagnosticSource
            {
                File = record.SourceFile,
                Sheet = record.SourceSheet,
                Cell = match.Groups[1].Value,
            };
        }

        if (row.Fields != null && data is DBean bean)
        {
            foreach (var field in bean.ImplType.HierarchyFields)
            {
                var selected = string.IsNullOrEmpty(field.CurrentVariantNameWithFieldName)
                    ? null
                    : row.GetSubTitleNamedRow(field.CurrentVariantNameWithFieldName);
                selected ??= row.GetSubTitleNamedRow(field.Name);
                if (selected == null && !string.IsNullOrEmpty(field.Alias))
                {
                    selected = row.GetSubTitleNamedRow(field.Alias);
                }

                if (selected != null)
                {
                    CaptureLocations(
                        record,
                        selected,
                        string.IsNullOrEmpty(path) ? field.Name : path + "." + field.Name,
                        bean.GetField(field.Name)
                    );
                }
            }
        }

        var elements = data switch
        {
            DList x => x.Datas,
            DArray x => x.Datas,
            DSet x => x.Datas,
            _ => null,
        };
        if (row.Elements != null && elements != null)
        {
            for (int i = 0; i < Math.Min(row.Elements.Count, elements.Count); i++)
            {
                CaptureLocations(record, row.Elements[i], path + $"[{i}]", elements[i]);
            }
        }
    }
}
