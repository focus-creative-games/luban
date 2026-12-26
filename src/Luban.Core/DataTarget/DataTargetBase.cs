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

using System.Reflection;
using System.Text;
using Luban.Defs;
using Luban.Utils;

namespace Luban.DataTarget;

public abstract class DataTargetBase : IDataTarget
{
    protected GenerationContext Data { get; private set; }
    protected EnvManager Options { get; private set; }

    public const string FamilyPrefix = "tableExporter";

    public string Name => GetType().GetCustomAttribute<DataTargetAttribute>().Name;

    public virtual Encoding FileEncoding
    {
        get
        {
            string encoding = Options.GetOptionOrDefault(Name, BuiltinOptionNames.FileEncoding, true, "");
            return string.IsNullOrEmpty(encoding) ? Encoding.UTF8 : System.Text.Encoding.GetEncoding(encoding);
        }
    }

    public virtual AggregationType AggregationType => AggregationType.Table;

    public virtual bool ExportAllRecords => false;

    protected abstract string DefaultOutputFileExt { get; }

    protected string OutputFileExt { get; private set; }

    public void Initialize(GenerationContext data, EnvManager options)
    {
        Data = data;
        Options = options ?? throw new ArgumentNullException(nameof(options));
        OutputFileExt = DefaultOutputFileExt;
        var dataTargetAttr = GetType().GetCustomAttribute<DataTargetAttribute>();
        if (dataTargetAttr == null)
        {
            return;
        }

        var namespaze = dataTargetAttr.Name;
        var optionName = BuiltinOptionNames.OutputDataExtension;
        if (Options.TryGetOption(namespaze, optionName, false, out var optionExt))
        {
            if (!string.IsNullOrWhiteSpace(optionExt))
            {
                OutputFileExt = optionExt;
            }
        }
    }

    public abstract OutputFile ExportTable(DefTable table, List<Record> records);

    public virtual OutputFile ExportTables(List<DefTable> tables)
    {
        throw new NotSupportedException();
    }

    public virtual OutputFile ExportRecord(DefTable table, Record record)
    {
        throw new NotSupportedException();
    }

    private string GetLineEnding()
    {
        string endings = Options.GetOptionOrDefault("data", BuiltinOptionNames.LineEnding, true, "").ToLowerInvariant();
        return StringUtil.GetLineEnding(endings);
    }

    protected OutputFile CreateOutputFile(string path, string content)
    {
        string finalContent = content.ReplaceLineEndings(GetLineEnding());
        return new OutputFile()
        {
            File = path,
            Content = finalContent,
            Encoding = FileEncoding,
        };
    }

    protected OutputFile CreateOutputFile(string path, byte[] content)
    {
        return new OutputFile()
        {
            File = path,
            Content = content,
            Encoding = FileEncoding,
        };
    }
}
