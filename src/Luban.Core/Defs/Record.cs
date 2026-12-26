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

using Luban.Datas;

namespace Luban.Defs;

public class Record
{
    public int AutoIndex { get; set; }

    public DBean Data { get; set; }

    public string Source { get; }

    public List<string> Tags { get; }

    public Dictionary<string, Luban.Diagnostics.DiagnosticSource> Locations { get; } = new();
    public string SourceFile { get; set; }
    public string SourceSheet { get; set; }
    public string SourcePath { get; set; }
    public int? SourceRecordIndex { get; set; }
    public Luban.Inspection.RecordOrigin Origin { get; set; }

    public Luban.Diagnostics.DiagnosticSource GetSource(string fieldPath = null)
    {
        var path = fieldPath ?? "";
        while (true)
        {
            if (Locations.TryGetValue(path, out var source))
            {
                return source;
            }

            var index = Math.Max(path.LastIndexOf('.'), path.LastIndexOf('['));
            if (index < 0)
            {
                break;
            }

            path = path[..index];
        }
        return new Luban.Diagnostics.DiagnosticSource
        {
            File = SourceFile ?? Source,
            Sheet = SourceSheet,
            Path = SourcePath == null ? null : SourcePath + (string.IsNullOrEmpty(fieldPath) ? "" : "." + fieldPath),
        };
    }

    public bool IsNotFiltered(List<string> includeTags, List<string> excludeTags)
    {
        if (Tags == null || Tags.Count == 0)
        {
            return true;
        }
        if (includeTags != null && includeTags.Count > 0)
        {
            return Tags.Any(includeTags.Contains);
        }
        return !Tags.Any(excludeTags.Contains);
    }

    public Record(DBean data, string source, List<string> tags)
    {
        Data = data;
        Source = source;
        Tags = tags;
    }
}
