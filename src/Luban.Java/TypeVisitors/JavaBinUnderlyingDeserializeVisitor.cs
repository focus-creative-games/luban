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

namespace Luban.Java.TypeVisitors;

class JavaBinUnderlyingDeserializeVisitor : ITypeFuncVisitor<string, string, int, string>
{
    protected CodeTargetContext Context { get; }
    private readonly Lazy<JavaDeclaringBoxTypeNameVisitor> _javaDeclaringBoxTypeNameVisitor;
    private readonly Lazy<JavaDeclaringTypeNameVisitor> _javaDeclaringTypeNameVisitor;

    public JavaBinUnderlyingDeserializeVisitor(CodeTargetContext context)
    {
        Context = context;
        _javaDeclaringBoxTypeNameVisitor = new(() => new JavaDeclaringBoxTypeNameVisitor(context));
        _javaDeclaringTypeNameVisitor = new(() => new JavaDeclaringTypeNameVisitor(context));
    }

    public string Accept(TBool type, string bufName, string fieldName, int depth)
    {
        return $"{fieldName} = {bufName}.readBool();";
    }

    public string Accept(TByte type, string bufName, string fieldName, int depth)
    {
        return $"{fieldName} = {bufName}.readByte();";
    }

    public string Accept(TShort type, string bufName, string fieldName, int depth)
    {
        return $"{fieldName} = {bufName}.readShort();";
    }

    public string Accept(TInt type, string bufName, string fieldName, int depth)
    {
        return $"{fieldName} = {bufName}.readInt();";
    }

    public string Accept(TLong type, string bufName, string fieldName, int depth)
    {
        return $"{fieldName} = {bufName}.readLong();";
    }

    public string Accept(TFloat type, string bufName, string fieldName, int depth)
    {
        return $"{fieldName} = {bufName}.readFloat();";
    }

    public string Accept(TDouble type, string bufName, string fieldName, int depth)
    {
        return $"{fieldName} = {bufName}.readDouble();";
    }

    public string Accept(TEnum type, string bufName, string fieldName, int depth)
    {
        string src = $"{bufName}.readInt()";
        string constructor = type.DefEnum.TypeConstructorWithTypeMapper(Context.Name);
        return $"{fieldName} = {(string.IsNullOrEmpty(constructor) ? src : $"{constructor}({src})")};";
    }

    public string Accept(TString type, string bufName, string fieldName, int depth)
    {
        return $"{fieldName} = {bufName}.readString();";
    }

    public string Accept(TBean type, string bufName, string fieldName, int depth)
    {
        string src = $"{type.DefBean.FullNameWithTopModule}.deserialize({bufName})";
        string constructor = type.DefBean.TypeConstructorWithTypeMapper(Context.Name);
        return $"{fieldName} = {(string.IsNullOrEmpty(constructor) ? src : $"{constructor}({src})")};";
    }

    public string Accept(TArray type, string bufName, string fieldName, int depth)
    {
        //return $"{{int n = {bufName}.readSize();{fieldName} = new {type.ElementType.Apply(_javaDeclaringTypeNameVisitor.Value)}[n];for(int i = 0 ; i < n ; i++) {{ {type.ElementType.Apply(_javaDeclaringTypeNameVisitor.Value)} _e;{type.ElementType.Apply(this, bufName, "_e")} {fieldName}[i] = _e;}}}}";
        var __n = $"__n{depth}";
        var __e = $"__e{depth}";
        var __i = $"__i{depth}";
        var typeStr = $"{type.ElementType.Apply(_javaDeclaringTypeNameVisitor.Value)}[{__n}]";
        if (type.Dimension > 1)
        {
            typeStr = $"{type.FinalElementType.Apply(_javaDeclaringTypeNameVisitor.Value)}[{__n}]";
            for (int i = 0; i < type.Dimension - 1; i++)
            {
                typeStr += "[]";
            }
        }
        return $"{{int {__n} = {bufName}.readSize(); {fieldName} = new {typeStr};for(int {__i} = 0 ; {__i} < {__n} ; {__i}++) {{ {type.ElementType.Apply(_javaDeclaringTypeNameVisitor.Value)} {__e};{type.ElementType.Apply(this, bufName, __e, depth + 1)} {fieldName}[{__i}] = {__e};}}}}";
    }

    public string Accept(TList type, string bufName, string fieldName, int depth)
    {
        //return $"{{int n = {bufName}.readSize();{fieldName} = new {type.Apply(_javaDeclaringTypeNameVisitor.Value)}(n);for(int i = 0 ; i < n ; i++) {{ {type.ElementType.Apply(_javaDeclaringBoxTypeNameVisitor.Value)} _e;  {type.ElementType.Apply(this, bufName, "_e")} {fieldName}.add(_e);}}}}";

        var __n = $"__n{depth}";
        var __e = $"__e{depth}";
        var __i = $"__i{depth}";
        return $"{{int {__n} = {bufName}.readSize(); {fieldName} = new {type.Apply(_javaDeclaringTypeNameVisitor.Value)}({__n});for(int {__i} = 0 ; {__i} < {__n} ; {__i}++) {{ {type.ElementType.Apply(_javaDeclaringBoxTypeNameVisitor.Value)} {__e};  {type.ElementType.Apply(this, bufName, __e, depth + 1)} {fieldName}.add({__e});}}}}";
    }

    public string Accept(TSet type, string bufName, string fieldName, int depth)
    {
        //return $"{{int n = {bufName}.readSize();{fieldName} = new {type.Apply(_javaDeclaringTypeNameVisitor.Value)}(n * 3 / 2);for(int i = 0 ; i < n ; i++) {{ {type.ElementType.Apply(_javaDeclaringBoxTypeNameVisitor.Value)} _e;  {type.ElementType.Apply(this, bufName, "_e")} {fieldName}.add(_e);}}}}";

        var __n = $"__n{depth}";
        var __e = $"__e{depth}";
        var __i = $"__i{depth}";
        return $"{{int {__n} = {bufName}.readSize(); {fieldName} = new {type.Apply(_javaDeclaringTypeNameVisitor.Value)}({__n} * 3 / 2);for(int {__i} = 0 ; {__i} < {__n} ; {__i}++) {{ {type.ElementType.Apply(_javaDeclaringBoxTypeNameVisitor.Value)} {__e};  {type.ElementType.Apply(this, bufName, __e, depth + 1)} {fieldName}.add({__e});}}}}";
    }

    public string Accept(TMap type, string bufName, string fieldName, int depth)
    {
        //return $"{{int n = {bufName}.readSize();{fieldName} = new {type.Apply(_javaDeclaringTypeNameVisitor.Value)}(n * 3 / 2);for(int i = 0 ; i < n ; i++) {{ {type.KeyType.Apply(_javaDeclaringBoxTypeNameVisitor.Value)} _k;  {type.KeyType.Apply(this, bufName, "_k")} {type.ValueType.Apply(_javaDeclaringBoxTypeNameVisitor.Value)} _v;  {type.ValueType.Apply(this, bufName, "_v")}     {fieldName}.put(_k, _v);}}}}";

        var __n = $"__n{depth}";
        var __k = $"__k{depth}";
        var __v = $"__v{depth}";
        var __i = $"__i{depth}";
        return $"{{int {__n} = {bufName}.readSize(); {fieldName} = new {type.Apply(_javaDeclaringTypeNameVisitor.Value)}({__n} * 3 / 2);for(int {__i} = 0 ; {__i} < {__n} ; {__i}++) {{ {type.KeyType.Apply(_javaDeclaringBoxTypeNameVisitor.Value)} {__k};  {type.KeyType.Apply(this, bufName, __k, depth + 1)} {type.ValueType.Apply(_javaDeclaringBoxTypeNameVisitor.Value)} {__v};  {type.ValueType.Apply(this, bufName, __v, depth + 1)}     {fieldName}.put({__k}, {__v});}}}}";
    }

    public string Accept(TDateTime type, string bufName, string fieldName, int depth)
    {
        return $"{fieldName} = {bufName}.readLong();";
    }
}
