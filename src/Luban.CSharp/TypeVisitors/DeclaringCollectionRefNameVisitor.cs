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

using Luban.CodeTarget;
using Luban.Defs;
using Luban.Diagnostics;
using Luban.Types;
using Luban.TypeVisitors;

namespace Luban.CSharp.TypeVisitors;

public class DeclaringCollectionRefNameVisitor : ITypeFuncVisitor<string>
{
    protected CodeTargetContext Context { get; }
    private readonly Lazy<DeclaringTypeNameVisitor> _declaringTypeNameVisitor;

    public DeclaringCollectionRefNameVisitor(CodeTargetContext context)
    {
        Context = context;
        _declaringTypeNameVisitor = new(() => new DeclaringTypeNameVisitor(context));
    }

    public string Accept(TBool type)
    {
        throw new NotImplementedException();
    }

    public string Accept(TByte type)
    {
        throw new NotImplementedException();
    }

    public string Accept(TShort type)
    {
        throw new NotImplementedException();
    }

    public string Accept(TInt type)
    {
        throw new NotImplementedException();
    }

    public string Accept(TLong type)
    {
        throw new NotImplementedException();
    }

    public string Accept(TFloat type)
    {
        throw new NotImplementedException();
    }

    public string Accept(TDouble type)
    {
        throw new NotImplementedException();
    }

    public string Accept(TEnum type)
    {
        throw new NotImplementedException();
    }

    public string Accept(TString type)
    {
        throw new NotImplementedException();
    }

    public string Accept(TDateTime type)
    {
        throw new NotImplementedException();
    }

    public string Accept(TBean type)
    {
        throw new NotImplementedException();
    }

    public string Accept(TArray type)
    {
        var refTable = GetCollectionRefTable(type);
        if (refTable != null)
        {
            return refTable.ValueTType.Apply(_declaringTypeNameVisitor.Value) + "[]";
        }
        throw new LubanException("error.codegen.collection_ref_fail", $"{type.ElementType}[]");
    }

    public string Accept(TList type)
    {
        var refTable = GetCollectionRefTable(type);
        if (refTable != null)
        {
            return $"{ConstStrings.ListTypeName}<{refTable.ValueTType.Apply(_declaringTypeNameVisitor.Value)}>";
        }
        throw new LubanException(
            "error.codegen.collection_ref_fail",
            $"{ConstStrings.ListTypeName}<{type.ElementType}>"
        );
    }

    public string Accept(TSet type)
    {
        var refTable = GetCollectionRefTable(type);
        if (refTable != null)
        {
            return $"{ConstStrings.HashSetTypeName}<{refTable.ValueTType.Apply(_declaringTypeNameVisitor.Value)}>";
        }
        throw new LubanException(
            "error.codegen.collection_ref_fail",
            $"{ConstStrings.HashSetTypeName}<{type.ElementType}>"
        );
    }

    public string Accept(TMap type)
    {
        var refTable = GetCollectionRefTable(type);
        if (refTable != null)
        {
            return $"{ConstStrings.HashMapTypeName}<{type.KeyType.Apply(_declaringTypeNameVisitor.Value)}, {refTable.ValueTType.Apply(_declaringTypeNameVisitor.Value)}>";
        }
        throw new LubanException(
            "error.codegen.collection_ref_fail",
            $"{ConstStrings.HashMapTypeName}<{type.KeyType}, {type.ValueType}>"
        );
    }

    private DefTable GetCollectionRefTable(TType type)
    {
        var refTag = type.GetTag("ref");
        if (refTag == null)
        {
            refTag = type.ElementType.GetTag("ref");
        }
        if (refTag == null)
        {
            return null;
        }
        if (Context.Data.Assembly.GetCfgTable(refTag.Replace("?", "")) is { } cfgTable)
        {
            return cfgTable;
        }
        return null;
    }
}
