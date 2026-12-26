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

namespace Luban.CSharp.TypeVisitors;

public class BinaryUnderlyingDeserializeVisitor : ITypeFuncVisitor<string, string, int, string>
{
    protected CodeTargetContext Context { get; }
    private readonly Lazy<DeclaringTypeNameVisitor> _declaringTypeNameVisitor;
    private readonly Lazy<UnderlyingDeclaringTypeNameVisitor> _underlyingDeclaringTypeNameVisitor;

    public BinaryUnderlyingDeserializeVisitor(CodeTargetContext context)
    {
        Context = context;
        _declaringTypeNameVisitor = new(() => new DeclaringTypeNameVisitor(context));
        _underlyingDeclaringTypeNameVisitor = new(() => new UnderlyingDeclaringTypeNameVisitor(context));
    }

    public string Accept(TBool type, string bufName, string fieldName, int depth)
    {
        return $"{fieldName} = {bufName}.ReadBool();";
    }

    public string Accept(TByte type, string bufName, string fieldName, int depth)
    {
        return $"{fieldName} = {bufName}.ReadByte();";
    }

    public string Accept(TShort type, string bufName, string fieldName, int depth)
    {
        return $"{fieldName} = {bufName}.ReadShort();";
    }

    public string Accept(TInt type, string bufName, string fieldName, int depth)
    {
        return $"{fieldName} = {bufName}.ReadInt();";
    }

    public string Accept(TLong type, string bufName, string fieldName, int depth)
    {
        return $"{fieldName} = {bufName}.ReadLong();";
    }

    public string Accept(TFloat type, string bufName, string fieldName, int depth)
    {
        return $"{fieldName} = {bufName}.ReadFloat();";
    }

    public string Accept(TDouble type, string bufName, string fieldName, int depth)
    {
        return $"{fieldName} = {bufName}.ReadDouble();";
    }

    public string Accept(TEnum type, string bufName, string fieldName, int depth)
    {
        return $"{fieldName} = ({type.Apply(_underlyingDeclaringTypeNameVisitor.Value)}){bufName}.ReadInt();";
    }

    public string Accept(TString type, string bufName, string fieldName, int depth)
    {
        return $"{fieldName} = {bufName}.ReadString();";
    }

    public string Accept(TDateTime type, string bufName, string fieldName, int depth)
    {
        string src = $"{bufName}.ReadLong()";
        return $"{fieldName} = {src};";
    }

    public string Accept(TBean type, string bufName, string fieldName, int depth)
    {
        string src =
            $"{CSharpUtil.GetFullNameWithGlobalQualifier(type.DefBean)}.Deserialize{type.DefBean.Name}({bufName})";
        string constructor = type.DefBean.TypeConstructorWithTypeMapper(Context.Name);
        return $"{fieldName} = {(string.IsNullOrEmpty(constructor) ? src : $"{constructor}({src})")};";
    }

    public string CreateNewArrayWithSize(TArray type, string n)
    {
        string typeStr = $"{type.ElementType.Apply(_declaringTypeNameVisitor.Value)}[{n}]";
        if (type.Dimension > 1)
        {
            typeStr = $"{type.FinalElementType.Apply(_underlyingDeclaringTypeNameVisitor.Value)}[{n}]";
            for (int i = 0; i < type.Dimension - 1; i++)
            {
                typeStr += "[]";
            }
        }
        return typeStr;
    }

    public string Accept(TArray type, string bufName, string fieldName, int depth)
    {
        string n = $"__n{depth}";
        string e = $"__e{depth}";
        string index = $"__index{depth}";
        string typeStr = CreateNewArrayWithSize(type, n);
        return $"{{int {n} = {bufName}.ReadSize(); {fieldName} = new {typeStr};for(var {index} = 0 ; {index} < {n} ; {index}++) {{ {type.ElementType.Apply(_declaringTypeNameVisitor.Value)} {e};{type.ElementType.Apply(this, bufName, $"{e}", depth + 1)} {fieldName}[{index}] = {e};}}}}";
    }

    public string Accept(TList type, string bufName, string fieldName, int depth)
    {
        string n = $"n{depth}";
        string e = $"_e{depth}";
        string i = $"i{depth}";
        return $"{{int {n} = {bufName}.ReadSize(); {fieldName} = new {type.Apply(_declaringTypeNameVisitor.Value)}({n});for(var {i} = 0 ; {i} < {n} ; {i}++) {{ {type.ElementType.Apply(_declaringTypeNameVisitor.Value)} {e};  {type.ElementType.Apply(this, bufName, $"{e}", depth + 1)} {fieldName}.Add({e});}}}}";
    }

    public string Accept(TSet type, string bufName, string fieldName, int depth)
    {
        string n = $"n{depth}";
        string e = $"_e{depth}";
        string i = $"i{depth}";
        return $"{{int {n} = {bufName}.ReadSize(); {fieldName} = new {type.Apply(_declaringTypeNameVisitor.Value)}(/*{n} * 3 / 2*/);for(var {i} = 0 ; {i} < {n} ; {i}++) {{ {type.ElementType.Apply(_declaringTypeNameVisitor.Value)} {e};  {type.ElementType.Apply(this, bufName, $"{e}", +1)} {fieldName}.Add({e});}}}}";
    }

    public string Accept(TMap type, string bufName, string fieldName, int depth)
    {
        string n = $"n{depth}";
        string k = $"_k{depth}";
        string v = $"_v{depth}";
        string i = $"i{depth}";
        return $"{{int {n} = {bufName}.ReadSize(); {fieldName} = new {type.Apply(_declaringTypeNameVisitor.Value)}({n} * 3 / 2);for(var {i} = 0 ; {i} < {n} ; {i}++) {{ {type.KeyType.Apply(_declaringTypeNameVisitor.Value)} {k};  {type.KeyType.Apply(this, bufName, k, depth + 1)} {type.ValueType.Apply(_declaringTypeNameVisitor.Value)} {v};  {type.ValueType.Apply(this, bufName, v, depth + 1)}     {fieldName}.Add({k}, {v});}}}}";
    }
}
