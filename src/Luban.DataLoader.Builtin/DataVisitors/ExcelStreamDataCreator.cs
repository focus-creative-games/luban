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

using Luban.DataLoader.Builtin.Excel;
using Luban.DataLoader.Builtin.Utils;
using Luban.Datas;
using Luban.Defs;
using Luban.Diagnostics;
using Luban.Types;
using Luban.TypeVisitors;
using Luban.Utils;

namespace Luban.DataLoader.Builtin.DataVisitors;

class ExcelStreamDataCreator : ITypeFuncVisitor<ExcelStream, DType>
{
    public static ExcelStreamDataCreator Ins { get; } = new();

    private bool CheckNull(bool nullable, object o)
    {
        return nullable && (o == null || (o is string s && s == "null"));
    }

    private static bool CreateBool(object x)
    {
        if (x is bool b)
        {
            return b;
        }
        var s = x.ToString().ToLower().Trim();
        return LoadDataUtil.ParseExcelBool(s);
    }

    public DType Accept(TBool type, ExcelStream x)
    {
        var d = x.Read();
        if (CheckNull(type.IsNullable, d))
        {
            return null;
        }
        return DBool.ValueOf(CreateBool(d));
    }

    public DType Accept(TByte type, ExcelStream x)
    {
        var d = x.Read();
        if (CheckNull(type.IsNullable, d))
        {
            return null;
        }
        if (!LoadDataUtil.TryParseExcelByteFromNumberOrConstAlias(type.Assembly, d.ToString(), out byte v))
        {
            throw new LubanException("error.data.invalid_byte", d);
        }
        return DByte.ValueOf(v);
    }

    public DType Accept(TShort type, ExcelStream x)
    {
        var d = x.Read();
        if (CheckNull(type.IsNullable, d))
        {
            return null;
        }
        if (!LoadDataUtil.TryParseExcelShortFromNumberOrConstAlias(type.Assembly, d.ToString(), out short v))
        {
            throw new LubanException("error.data.invalid_short", d);
        }
        return DShort.ValueOf(v);
    }

    public DType Accept(TInt type, ExcelStream x)
    {
        var d = x.Read();
        if (CheckNull(type.IsNullable, d))
        {
            return null;
        }
        var ds = d.ToString();
        //if (field?.Remapper is TEnum te)
        //{
        //    if (te.DefineEnum.TryValueByNameOrAlias(ds, out var c))
        //    {
        //        return DInt.ValueOf(c);
        //    }
        //}
        if (!LoadDataUtil.TryParseExcelIntFromNumberOrConstAlias(type.Assembly, ds, out var v))
        {
            throw new LubanException("error.data.invalid_int", d);
        }
        return DInt.ValueOf(v);
    }

    public DType Accept(TLong type, ExcelStream x)
    {
        var d = x.Read();
        if (CheckNull(type.IsNullable, d))
        {
            return null;
        }
        var ds = d.ToString();
        //if (field?.Remapper is TEnum te)
        //{
        //    if (te.DefineEnum.TryValueByNameOrAlias(ds, out var c))
        //    {
        //        return DLong.ValueOf(c);
        //    }
        //}
        if (!LoadDataUtil.TryParseExcelLongFromNumberOrConstAlias(type.Assembly, ds, out var v))
        {
            throw new LubanException("error.data.invalid_long", d);
        }
        return DLong.ValueOf(v);
    }

    public DType Accept(TFloat type, ExcelStream x)
    {
        var d = x.Read();
        if (CheckNull(type.IsNullable, d))
        {
            return null;
        }
        if (!float.TryParse(d.ToString(), out var v))
        {
            throw new LubanException("error.data.invalid_float", d);
        }
        return DFloat.ValueOf(v);
    }

    public DType Accept(TDouble type, ExcelStream x)
    {
        var d = x.Read();
        if (CheckNull(type.IsNullable, d))
        {
            return null;
        }
        if (!double.TryParse(d.ToString(), out var v))
        {
            throw new LubanException("error.data.invalid_double", d);
        }
        return DDouble.ValueOf(v);
    }

    public DType Accept(TEnum type, ExcelStream x)
    {
        var d = x.Read();
        if (CheckNull(type.IsNullable, d))
        {
            return null;
        }
        if (d == null)
        {
            throw new LubanException("error.data.enum_empty");
        }
        return new DEnum(type, d.ToString().Trim());
    }

    public DType Accept(TString type, ExcelStream x)
    {
        var d = x.Read();
        var s = SheetDataCreator.ParseString(d, type.IsNullable);
        if (s == null)
        {
            if (type.IsNullable)
            {
                return null;
            }
            throw new LubanException("error.data.not_nullable");
        }
        return DString.ValueOf(type, s);
    }

    public DType Accept(TDateTime type, ExcelStream x)
    {
        var d = x.Read();
        if (CheckNull(type.IsNullable, d))
        {
            return null;
        }
        if (d is System.DateTime datetime)
        {
            return new DDateTime(datetime, type.TimeZone);
        }
        return DataUtil.CreateDateTime(d.ToString(), type.TimeZone);
    }

    private List<DType> CreateBeanFields(DefBean bean, ExcelStream stream)
    {
        var list = new List<DType>();
        foreach (DefField f in bean.HierarchyFields)
        {
            try
            {
                //string sep = f.Tags.TryGetValue("tag", out var s) ? s : null;
                //if (string.IsNullOrWhiteSpace(sep))
                //{
                list.Add(f.CType.Apply(this, stream));
                //}
                //else
                //{
                //    list.Add(f.CType.Apply(this, new ExcelStream(stream.ReadCell(), sep)));
                //}
            }
            catch (DataCreateException dce)
            {
                dce.Push(bean, f);
                throw;
            }
            catch (Exception e)
            {
                var dce = new DataCreateException(e, stream.LastReadDataInfo);
                dce.Push(bean, f);
                throw dce;
            }
        }
        return list;
    }

    public DType Accept(TBean type, ExcelStream x)
    {
        var originBean = type.DefBean;
        if (!string.IsNullOrEmpty(originBean.Sep))
        {
            x = new ExcelStream(x.ReadCell(), originBean.Sep);
        }
        else
        {
            x = TrySep(type, x);
        }

        if (originBean.IsAbstractType)
        {
            string subType = x.Read().ToString();
            if (subType.ToLower().Trim() == FieldNames.BeanNullType)
            {
                if (!type.IsNullable)
                {
                    throw new LubanException("error.data.bean_not_nullable", originBean.FullName);
                }
                return null;
            }
            DefBean implType = DataUtil.GetImplTypeByNameOrAlias(originBean, subType);
            return new DBean(type, implType, CreateBeanFields(implType, x));
        }
        else
        {
            if (type.IsNullable)
            {
                if (x.TryPeek(out object subTypeObj)) //ToString().Trim();
                {
                    string subType = subTypeObj.ToString().Trim();

                    if (subType == FieldNames.BeanNullType)
                    {
                        x.Read();
                        return null;
                    }
                    else if (subType == FieldNames.BeanNotNullType || subType == originBean.Name)
                    {
                        x.Read();
                        //throw new Exception($"type:'{originBean.FullName}' 可空标识:'{subType}' 不合法（只能为{FieldNames.BeanNotNullType}或{FieldNames.BeanNullType}或{originBean.Name})");
                    }
                }
            }
            return new DBean(type, originBean, CreateBeanFields(originBean, x));
        }
    }

    private static ExcelStream TrySep(TType type, ExcelStream stream)
    {
        string sep = type.GetTag("sep");

        if (!string.IsNullOrEmpty(sep) && !stream.TryReadEOF())
        {
            stream = new ExcelStream(stream.ReadCell(), sep);
        }
        return stream;
    }

    // 容器类统统不支持 type.IsNullable
    // 因为貌似没意义？
    public List<DType> ReadList(TType type, TType eleType, ExcelStream stream)
    {
        var datas = new List<DType>();
        stream = TrySep(type, stream);
        while (!stream.TryReadEOF())
        {
            datas.Add(eleType.Apply(this, stream));
        }
        return datas;
    }

    public DType Accept(TArray type, ExcelStream x)
    {
        return new DArray(type, ReadList(type, type.ElementType, x));
    }

    public DType Accept(TList type, ExcelStream x)
    {
        return new DList(type, ReadList(type, type.ElementType, x));
    }

    public DType Accept(TSet type, ExcelStream x)
    {
        return new DSet(type, ReadList(type, type.ElementType, x));
    }

    public DType Accept(TMap type, ExcelStream stream)
    {
        //x = SepIfNeed(type, x);
        stream = TrySep(type, stream);

        var datas = new Dictionary<DType, DType>();
        while (!stream.TryReadEOF())
        {
            var key = type.KeyType.Apply(this, stream);
            var value = type.ValueType.Apply(this, stream);
            if (!datas.TryAdd(key, value))
            {
                throw new LubanException("error.data.map_duplicate_key", key);
            }
        }
        return new DMap(type, datas);
    }
}
