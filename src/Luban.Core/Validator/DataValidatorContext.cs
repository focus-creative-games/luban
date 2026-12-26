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
using Luban.Defs;
using Luban.Diagnostics;
using Luban.Pipeline;
using Luban.Utils;

namespace Luban.Validator;

public class DataValidatorContext
{
    private static readonly NLog.Logger s_logger = NLog.LogManager.GetCurrentClassLogger();

    [field: ThreadStatic]
    public static DataValidatorVisitor CurrentVisitor { get; set; }

    public static string CurrentRecordPath => TypeUtil.MakeFullName(CurrentVisitor.Path);

    public DefAssembly Assembly { get; }

    public DiagnosticItem CreateDiagnostic(
        IDataValidator validator,
        DType value,
        string code,
        string message,
        object expected = null,
        IEnumerable<DiagnosticSource> related = null
    )
    {
        var visitor = CurrentVisitor;
        var table = visitor?.CurrentTable;
        var record = visitor?.CurrentValidateRecord;
        var path = visitor?.FieldPath;
        var source = record?.GetSource(path);
        object key =
            table == null || record == null || table.IndexList.Count == 0
                ? null
                : table.IndexList.ToDictionary(
                    i => i.IndexField.Name,
                    i => ValidationSession.Value(record.Data.Fields[i.IndexFieldIdIndex])
                );
        return new DiagnosticItem
        {
            Category = "validation",
            Code = code,
            Rule = ValidationSession.RuleName(validator),
            Message = message,
            Table = table?.FullName,
            RecordKey = key,
            RecordIndex = record?.AutoIndex,
            FieldPath = path,
            ActualValue = ValidationSession.Value(value),
            Expected = expected ?? new { constraint = validator.Args },
            Source = source,
            File = source?.File,
            Location = source?.Cell ?? source?.Path ?? source?.Sheet,
            RelatedLocations = related?.ToList(),
        };
    }

    public void Fail(IDataValidator validator, DType value, string code, object expected, params object[] messageArgs)
    {
        var message = MessageCatalog.Format(code, messageArgs);
        s_logger.Error(message);
        PipelineScope.Current.Validation.Add(CreateDiagnostic(validator, value, code, message, expected));
    }

    public void Run(IDataValidator validator, Luban.Types.TType type, DType value) =>
        PipelineScope.Current.Validation.RunRule(validator, type, value, this, CurrentVisitor.IsUnchecked);

    public DataValidatorContext(DefAssembly ass)
    {
        this.Assembly = ass;
    }

    public void ValidateTables(IEnumerable<DefTable> tables)
    {
        var tasks = new List<Task>();
        foreach (var t in tables)
        {
            tasks.Add(
                Task.Run(() =>
                {
                    var records = GenerationContext.Current.GetTableAllDataList(t);
                    var visitor = new DataValidatorVisitor(this);
                    try
                    {
                        CurrentVisitor = visitor;
                        visitor.ValidateTable(t, records);
                    }
                    finally
                    {
                        CurrentVisitor = null;
                    }
                })
            );
        }

        Task.WaitAll(tasks.ToArray());
    }
}
