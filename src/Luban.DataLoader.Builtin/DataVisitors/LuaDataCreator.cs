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
using Luban.Types;
using Luban.TypeVisitors;
using Luban.Utils;
using Neo.IronLua;

namespace Luban.DataLoader.Builtin.DataVisitors;

class LuaDataCreator : ITypeFuncVisitor<object, DefAssembly, DType>
{
    public static LuaDataCreator Ins { get; } = new();

    public DType Accept(TBool type, object x, DefAssembly ass)
    {
        return DBool.ValueOf((bool)x);
    }

    public DType Accept(TByte type, object x, DefAssembly ass)
    {
        return DByte.ValueOf((byte)(int)x);
    }

    public DType Accept(TShort type, object x, DefAssembly ass)
    {
        return DShort.ValueOf((short)(int)x);
    }

    public DType Accept(TInt type, object x, DefAssembly ass)
    {
        return DInt.ValueOf((int)x);
    }

    private long ToLong(object x)
    {
        return x switch
        {
            int a => a,
            long b => b,
            double c => (long)c,
            float d => (long)d,
            _ => throw new LubanException("error.data.invalid_long", x),
        };
    }

    private float ToFloat(object x)
    {
        return x switch
        {
            int a => a,
            long b => b,
            double c => (float)c,
            float d => d,
            _ => throw new LubanException("error.data.invalid_float", x),
        };
    }

    private double ToDouble(object x)
    {
        return x switch
        {
            int a => a,
            long b => b,
            double c => c,
            float d => d,
            _ => throw new LubanException("error.data.invalid_double", x),
        };
    }

    public DType Accept(TLong type, object x, DefAssembly ass)
    {
        return DLong.ValueOf(ToLong(x));
    }

    public DType Accept(TFloat type, object x, DefAssembly ass)
    {
        return DFloat.ValueOf(ToFloat(x));
    }

    public DType Accept(TDouble type, object x, DefAssembly ass)
    {
        return DDouble.ValueOf(ToDouble(x));
    }

    public DType Accept(TEnum type, object x, DefAssembly ass)
    {
        return new DEnum(type, x?.ToString());
    }

    public DType Accept(TString type, object x, DefAssembly ass)
    {
        if (x is string s)
        {
            return DString.ValueOf(type, s);
        }
        else
        {
            throw new LubanException("error.data.invalid_string", x);
        }
    }

    private object GetBeanField(LuaTable table, DefField f)
    {
        object ele;
        if (!string.IsNullOrEmpty(f.CurrentVariantNameWithoutFieldName))
        {
            ele = table[f.CurrentVariantNameWithFieldName];
            if (ele != null)
            {
                return ele;
            }
        }
        ele = table[f.Name];
        if (ele == null && !string.IsNullOrEmpty(f.Alias))
        {
            ele = table[f.Alias];
        }
        return ele;
    }

    public DType Accept(TBean type, object x, DefAssembly ass)
    {
        var table = (LuaTable)x;
        var bean = type.DefBean;

        DefBean implBean;
        if (bean.IsAbstractType)
        {
            string subType;
            if (table.ContainsKey(FieldNames.LuaTypeNameKey))
            {
                subType = (string)(table[FieldNames.LuaTypeNameKey]);
            }
            else if (table.ContainsKey(FieldNames.FallbackTypeNameKey))
            {
                subType = (string)table[FieldNames.FallbackTypeNameKey];
            }
            else
            {
                throw new LubanException("error.data.polymorphic_need_type", bean.FullName, FieldNames.LuaTypeNameKey);
            }
            implBean = DataUtil.GetImplTypeByNameOrAlias(bean, subType);
        }
        else
        {
            implBean = bean;
        }

        var fields = new List<DType>();
        foreach (DefField f in implBean.HierarchyFields)
        {
            var ele = GetBeanField(table, f);

            if (ele != null)
            {
                try
                {
                    // Console.WriteLine("field:{0} type:{1} value:{2}", field.Name, ele.GetType(), ele);
                    fields.Add(f.CType.Apply(this, ele, ass));
                }
                catch (DataCreateException dce)
                {
                    dce.Push(implBean, f);
                    throw;
                }
                catch (Exception e)
                {
                    var dce = new DataCreateException(e, "");
                    dce.Push(bean, f);
                    throw dce;
                }
            }
            else if (f.CType.IsNullable)
            {
                fields.Add(null);
            }
            else
            {
                throw new LubanException("error.data.missing_field", implBean.FullName, f.Name);
            }
        }
        return new DBean(type, implBean, fields);
    }

    private List<DType> ReadList(TType type, LuaTable e, DefAssembly ass)
    {
        var list = new List<DType>();
        foreach (var c in e.ArrayList)
        {
            list.Add(type.Apply(this, c, ass));
        }
        return list;
    }

    public DType Accept(TArray type, object x, DefAssembly ass)
    {
        return new DArray(type, ReadList(type.ElementType, (LuaTable)x, ass));
    }

    public DType Accept(TList type, object x, DefAssembly ass)
    {
        return new DList(type, ReadList(type.ElementType, (LuaTable)x, ass));
    }

    public DType Accept(TSet type, object x, DefAssembly ass)
    {
        return new DSet(type, ReadList(type.ElementType, (LuaTable)x, ass));
    }

    public DType Accept(TMap type, object x, DefAssembly ass)
    {
        var table = (LuaTable)x;
        var map = new Dictionary<DType, DType>();
        foreach (var e in table.Values)
        {
            DType key = type.KeyType.Apply(this, e.Key, ass);
            DType value = type.ValueType.Apply(this, e.Value, ass);
            if (!map.TryAdd(key, value))
            {
                throw new LubanException("error.data.map_duplicate_key", key);
            }
        }
        return new DMap(type, map);
    }

    public DType Accept(TDateTime type, object x, DefAssembly ass)
    {
        return DataUtil.CreateDateTime(x.ToString(), type.TimeZone);
    }
}
