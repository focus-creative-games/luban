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
using Luban.Rust;
using Luban.Rust.TemplateExtensions;
using Luban.Rust.TypeVisitors;
using Luban.Types;
using Luban.TypeVisitors;

namespace Luban.CSharp.TypeVisitors;

public class BinaryUnderlyingDeserializeVisitor : ITypeFuncVisitor<string, string, int, string>
{
    protected CodeTargetContext Context { get; }
    private readonly Lazy<RustCommonTemplateExtension> _rustCommonTemplateExtension;
    private readonly Lazy<RustDeclaringTypeNameVisitor> _rustDeclaringTypeNameVisitor;

    public BinaryUnderlyingDeserializeVisitor(CodeTargetContext context)
    {
        Context = context;
        _rustCommonTemplateExtension = new(() => new RustCommonTemplateExtension(context));
        _rustDeclaringTypeNameVisitor = new(() => new RustDeclaringTypeNameVisitor(context));
    }

    public string Accept(TBool type, string bufName, string fieldName, int depth)
    {
        return $"{bufName}.read_bool()";
    }

    public string Accept(TByte type, string bufName, string fieldName, int depth)
    {
        return $"{bufName}.read_byte()";
    }

    public string Accept(TShort type, string bufName, string fieldName, int depth)
    {
        return $"{bufName}.read_short()";
    }

    public string Accept(TInt type, string bufName, string fieldName, int depth)
    {
        return $"{bufName}.read_int()";
    }

    public string Accept(TLong type, string bufName, string fieldName, int depth)
    {
        return $"{bufName}.read_long()";
    }

    public string Accept(TFloat type, string bufName, string fieldName, int depth)
    {
        return $"{bufName}.read_float()";
    }

    public string Accept(TDouble type, string bufName, string fieldName, int depth)
    {
        return $"{bufName}.read_double()";
    }

    public string Accept(TEnum type, string bufName, string fieldName, int depth)
    {
        return type.DefEnum.IsFlags
            ? $"{type.Apply(_rustDeclaringTypeNameVisitor.Value)}::from_bits_truncate({bufName}.read_uint())"
            : $"{bufName}.read_int().into()";
    }

    public string Accept(TString type, string bufName, string fieldName, int depth)
    {
        return $"{bufName}.read_string()";
    }

    public string Accept(TDateTime type, string bufName, string fieldName, int depth)
    {
        return $"{bufName}.read_ulong()";
    }

    public string Accept(TBean type, string bufName, string fieldName, int depth)
    {
        return type.DefBean.IsAbstractType
            ? $"{_rustCommonTemplateExtension.Value.FullName(type.DefBean)}::new({bufName})?"
            : $"{type.Apply(_rustDeclaringTypeNameVisitor.Value)}::new({bufName})?";
    }

    public string Accept(TArray type, string bufName, string fieldName, int depth)
    {
        string n = $"n{depth}";
        string e = $"_e{depth}";
        return $"{{let {n} = std::cmp::min({bufName}.read_size(), {bufName}.size());let mut {e} = vec![]; for _ in 0..{n} {{ {e}.push({type.ElementType.Apply(this, bufName, $"{e}", depth + 1)}); }} {e} }}";
    }

    public string Accept(TList type, string bufName, string fieldName, int depth)
    {
        string n = $"n{depth}";
        string e = $"_e{depth}";
        return $"{{let {n} = std::cmp::min({bufName}.read_size(), {bufName}.size());let mut {e} = vec![]; for _ in 0..{n} {{ {e}.push({type.ElementType.Apply(this, bufName, $"{e}", depth + 1)}); }} {e} }}";
    }

    public string Accept(TSet type, string bufName, string fieldName, int depth)
    {
        string n = $"n{depth}";
        string e = $"_e{depth}";
        return $"{{let {n} = std::cmp::min({bufName}.read_size(), {bufName}.size());let mut {e} = {ConstantStrings.SetType}::default(); for _ in 0..{n} {{ {e}.insert({type.ElementType.Apply(this, bufName, $"{e}", depth + 1)}); }} {e} }}";
    }

    public string Accept(TMap type, string bufName, string fieldName, int depth)
    {
        string n = $"n{depth}";
        string e = $"_e{depth}";
        string k = $"_k{depth}";
        string v = $"_v{depth}";
        return $"{{let {n} = std::cmp::min({bufName}.read_size(), {bufName}.size()); let mut {e} = {ConstantStrings.MapType}::with_capacity({n} * 3 / 2);for _ in 0..{n} {{ let {k} = {type.KeyType.Apply(this, bufName, k, depth + 1)}; let {v} = {type.ValueType.Apply(this, bufName, v, depth + 1)}; {e}.insert({k}, {v});}} {e} }}";
    }
}
