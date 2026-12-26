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

using System.Text.Json;
using Luban.DataLoader.Builtin.DataVisitors;
using Luban.Datas;
using Luban.Defs;
using Luban.Diagnostics;
using Luban.Types;
using Luban.Utils;

namespace Luban.DataLoader.Builtin.Json;

[DataLoader("json")]
public class JsonDataSource : DataLoaderBase
{
    private JsonElement _data;
    private string _sourcePath = "$";

    public override void Load(string rawUrl, string sheetOrFieldName, Stream stream)
    {
        RawUrl = rawUrl;
        this._data = JsonDocument
            .Parse(
                stream,
                new JsonDocumentOptions() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip }
            )
            .RootElement;

        if (!string.IsNullOrEmpty(sheetOrFieldName))
        {
            if (sheetOrFieldName.StartsWith("*"))
            {
                sheetOrFieldName = sheetOrFieldName.Substring(1);
            }
            if (!string.IsNullOrEmpty(sheetOrFieldName))
            {
                foreach (var subField in sheetOrFieldName.Split('.'))
                {
                    _data = _data.GetProperty(subField);
                    _sourcePath += "[" + JsonSerializer.Serialize(subField) + "]";
                }
            }
        }
    }

    public override List<Record> ReadMulti(TBean type)
    {
        var records = new List<Record>();
        int index = 0;
        foreach (var ele in _data.EnumerateArray())
        {
            Record rec = ReadRecord(ele, type, _sourcePath + $"[{index}]");
            if (rec != null)
            {
                rec.SourceRecordIndex = index;
            }

            index++;
            if (rec != null)
            {
                records.Add(rec);
            }
        }
        return records;
    }

    private Record ReadRecord(JsonElement ele, TBean type, string sourcePath)
    {
        List<string> tags;
        if (ele.TryGetProperty(FieldNames.TagKey, out var tagEle))
        {
            var tagName = tagEle.GetString();
            if (DataUtil.IsIgnoreTag(tagName))
            {
                return null;
            }
            tags = DataUtil.ParseTags(tagName);
        }
        else
        {
            tags = null;
        }

        var data = (DBean)type.Apply(JsonDataCreator.Ins, ele, type.DefBean.Assembly);
        var record = new Record(data, RawUrl, tags) { SourceFile = RawUrl, SourcePath = sourcePath };
        CaptureLocations(record, data, ele, "", sourcePath);
        return record;
    }

    private static void CaptureLocations(Record record, DType value, JsonElement raw, string path, string rawPath)
    {
        record.Locations[path] = new DiagnosticSource { File = record.SourceFile, Path = rawPath };
        if (value is DBean bean)
        {
            foreach (var field in bean.ImplType.HierarchyFields)
            {
                var name = new[] { field.CurrentVariantNameWithFieldName, field.Name, field.Alias }.FirstOrDefault(n =>
                    !string.IsNullOrEmpty(n) && raw.TryGetProperty(n, out _)
                );
                if (name == null)
                {
                    continue;
                }

                CaptureLocations(
                    record,
                    bean.GetField(field.Name),
                    raw.GetProperty(name),
                    string.IsNullOrEmpty(path) ? field.Name : path + "." + field.Name,
                    rawPath + "[" + JsonSerializer.Serialize(name) + "]"
                );
            }
        }
        else if (value is DMap map)
        {
            int i = 0;
            foreach (var entry in map.DataMap)
            {
                var keyPath = path + "[" + JsonSerializer.Serialize(ValidationSession.Value(entry.Key)) + "]";
                CaptureLocations(record, entry.Key, raw[i][0], keyPath + ".$key", rawPath + $"[{i}][0]");
                CaptureLocations(record, entry.Value, raw[i][1], keyPath, rawPath + $"[{i}][1]");
                i++;
            }
        }
        else
        {
            var elements = value switch
            {
                DList x => x.Datas,
                DArray x => x.Datas,
                DSet x => x.Datas,
                _ => null,
            };
            if (elements != null)
            {
                for (int i = 0; i < elements.Count; i++)
                {
                    CaptureLocations(record, elements[i], raw[i], path + $"[{i}]", rawPath + $"[{i}]");
                }
            }
        }
    }

    public override Record ReadOne(TBean type)
    {
        return ReadRecord(_data, type, _sourcePath);
    }
}
