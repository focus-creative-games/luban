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
using Luban.Pipeline;
using Luban.Types;
using Luban.TypeVisitors;
using Luban.Utils;

namespace Luban.Validator;

public class DataValidatorVisitor : TypeActionVisitorAdaptor<DType>
{
    private readonly Stack<object> _path = new();
    private readonly List<string> _fields = new();
    public Stack<object> Path => _path;
    public DataValidatorContext Ctx { get; }
    public Record CurrentValidateRecord { get; set; }
    public DefTable CurrentTable { get; private set; }
    public bool IsUnchecked { get; private set; }
    public string FieldPath => string.Concat(_fields).TrimStart('.');

    public DataValidatorVisitor(DataValidatorContext ctx) => Ctx = ctx;

    public void ValidateTable(DefTable table, List<Record> records)
    {
        CurrentTable = table;
        foreach (var record in records)
        {
            CurrentValidateRecord = record;
            IsUnchecked = DataUtil.IsUnchecked(record);
            Ctx.Validation.RecordValidated(IsUnchecked);
            _path.Clear();
            _fields.Clear();
            _path.Push(table.FullName);
            if (table.IsMapTable)
            {
                _path.Push(record.Data.Fields[table.IndexFieldIdIndex]);
            }

            Visit(table.ValueTType, record.Data);
        }
    }

    private void Visit(TType type, DType data)
    {
        if (type.Validators.Count > 0)
        {
            var position = new RecordValidationContext(
                CurrentTable,
                CurrentValidateRecord,
                FieldPath,
                TypeUtil.MakeFullName(_path),
                IsUnchecked
            );
            var context = Ctx.ForRecord(position);
            foreach (var validator in type.Validators)
            {
                context.Run(validator, type, data);
            }
        }

        if (data != null)
        {
            type.Apply(this, data);
        }
    }

    private void At(object path, string field, Action visit)
    {
        _path.Push(path);
        _fields.Add(field);
        try
        {
            visit();
        }
        finally
        {
            _path.Pop();
            _fields.RemoveAt(_fields.Count - 1);
        }
    }

    public override void Accept(TBean type, DType data)
    {
        var bean = (DBean)data;
        var fields = ((DefBean)type.DefBean.Assembly.GetDefType(bean.ImplType.FullName)).HierarchyFields;
        for (var i = 0; i < bean.Fields.Count; i++)
        {
            var field = fields[i];
            var value = bean.Fields[i];
            At(field.Name, "." + field.Name, () => Visit(field.CType, value));
        }
    }

    private void List(TType element, List<DType> values)
    {
        for (var i = 0; i < values.Count; i++)
        {
            var index = i;
            At(index, $"[{index}]", () => Visit(element, values[index]));
        }
    }

    public override void Accept(TArray type, DType data) => List(type.ElementType, ((DArray)data).Datas);

    public override void Accept(TList type, DType data) => List(type.ElementType, ((DList)data).Datas);

    public override void Accept(TSet type, DType data) => List(type.ElementType, ((DSet)data).Datas);

    public override void Accept(TMap type, DType data)
    {
        foreach (var entry in ((DMap)data).DataMap)
        {
            var key = System.Text.Json.JsonSerializer.Serialize(Luban.Diagnostics.ValidationSession.Value(entry.Key));
            At(entry.Key, $"[{key}]", () =>
            {
                At("$key", ".$key", () => Visit(type.KeyType, entry.Key));
                Visit(type.ValueType, entry.Value);
            });
        }
    }
}
