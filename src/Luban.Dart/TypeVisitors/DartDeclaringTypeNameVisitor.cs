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
using Luban.Types;
using Luban.TypeVisitors;
using Luban.Utils;

namespace Luban.Dart.TypeVisitors;

class DartDeclaringTypeNameVisitor : ITypeFuncVisitor<string>
{
    protected CodeTargetContext Context { get; }
    private readonly Lazy<DartDeclaringBoxTypeNameVisitor> _dartDeclaringBoxTypeNameVisitor;

    public DartDeclaringTypeNameVisitor(CodeTargetContext context)
    {
        Context = context;
        _dartDeclaringBoxTypeNameVisitor = new(() => new DartDeclaringBoxTypeNameVisitor(context));
    }

    public virtual string Accept(TBool type)
    {
        return type.IsNullable ? "bool?" : "bool";
    }

    public virtual string Accept(TByte type)
    {
        return type.IsNullable ? "int?" : "int";
    }

    public virtual string Accept(TShort type)
    {
        return type.IsNullable ? "int?" : "int";
    }

    public virtual string Accept(TInt type)
    {
        return type.IsNullable ? "int?" : "int";
    }

    public virtual string Accept(TLong type)
    {
        return type.IsNullable ? "int?" : "int";
    }

    public virtual string Accept(TFloat type)
    {
        return type.IsNullable ? "double?" : "double";
    }

    public virtual string Accept(TDouble type)
    {
        return type.IsNullable ? "double?" : "double";
    }

    public virtual string Accept(TEnum type)
    {
        var name = type.DefEnum.TypeNameWithTypeMapper(Context.Name) ?? type.DefEnum.Name;
        if (type.IsNullable)
        {
            name += "?";
        }
        return name;
    }

    public string Accept(TString type)
    {
        return type.IsNullable ? "String?" : "String";
    }

    public virtual string Accept(TDateTime type)
    {
        return type.IsNullable ? "int?" : "int";
    }

    public string Accept(TBean type)
    {
        var name = type.DefBean.TypeNameWithTypeMapper(Context.Name) ?? type.DefBean.Name;
        if (type.IsNullable)
        {
            name += "?";
        }
        return name;
    }

    public string Accept(TArray type)
    {
        return $"List<{type.ElementType.Apply(_dartDeclaringBoxTypeNameVisitor.Value)}>";
    }

    public string Accept(TList type)
    {
        return $"List<{type.ElementType.Apply(_dartDeclaringBoxTypeNameVisitor.Value)}>";
    }

    public string Accept(TSet type)
    {
        return $"HashSet<{type.ElementType.Apply(_dartDeclaringBoxTypeNameVisitor.Value)}>";
    }

    public string Accept(TMap type)
    {
        return $"Map<{type.KeyType.Apply(_dartDeclaringBoxTypeNameVisitor.Value)}, {type.ValueType.Apply(_dartDeclaringBoxTypeNameVisitor.Value)}>";
    }
}
