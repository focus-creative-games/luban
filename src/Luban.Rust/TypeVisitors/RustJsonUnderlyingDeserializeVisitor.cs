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
using Luban.Rust.TemplateExtensions;
using Luban.Types;
using Luban.TypeVisitors;

namespace Luban.Rust.TypeVisitors;

public class RustJsonUnderlyingDeserializeVisitor : ITypeFuncVisitor<string, string, int, string>
{
    protected CodeTargetContext Context { get; }
    private readonly Lazy<RustCommonTemplateExtension> _rustCommonTemplateExtension;
    private readonly Lazy<RustDeclaringBoxTypeNameVisitor> _rustDeclaringBoxTypeNameVisitor;
    private readonly Lazy<RustDeclaringTypeNameVisitor> _rustDeclaringTypeNameVisitor;

    public RustJsonUnderlyingDeserializeVisitor(CodeTargetContext context)
    {
        Context = context;
        _rustCommonTemplateExtension = new(() => new RustCommonTemplateExtension(context));
        _rustDeclaringBoxTypeNameVisitor = new(() => new RustDeclaringBoxTypeNameVisitor(context));
        _rustDeclaringTypeNameVisitor = new(() => new RustDeclaringTypeNameVisitor(context));
    }

    public string Accept(TBool type, string json, string field, int depth)
    {
        return $"{json}.as_bool().unwrap()";
    }

    public string Accept(TByte type, string json, string field, int depth)
    {
        return $"{json}.as_u64().unwrap() as u8";
    }

    public string Accept(TShort type, string json, string field, int depth)
    {
        return $"{json}.as_i64().unwrap() as i16";
    }

    public string Accept(TInt type, string json, string field, int depth)
    {
        return $"{json}.as_i64().unwrap() as i32";
    }

    public string Accept(TLong type, string json, string field, int depth)
    {
        return $"{json}.as_i64().unwrap()";
    }

    public string Accept(TFloat type, string json, string field, int depth)
    {
        return $"{json}.as_f64().unwrap() as f32";
    }

    public string Accept(TDouble type, string json, string field, int depth)
    {
        return $"{json}.as_f64().unwrap()";
    }

    public string Accept(TEnum type, string json, string field, int depth)
    {
        return type.DefEnum.IsFlags
            ? $"{type.Apply(_rustDeclaringTypeNameVisitor.Value)}::from_bits_truncate(<u32 as std::str::FromStr>::from_str(&{json}.to_string()).unwrap())"
            : $"{json}.as_i64().unwrap().into()";
    }

    public string Accept(TString type, string json, string field, int depth)
    {
        return $"{json}.as_str().unwrap().to_string()";
    }

    public string Accept(TDateTime type, string json, string field, int depth)
    {
        return $"({json}.as_i64().unwrap() as u64)";
    }

    public string Accept(TBean type, string json, string field, int depth)
    {
        return type.DefBean.IsAbstractType
            ? $"{_rustCommonTemplateExtension.Value.FullName(type.DefBean)}::new(&{json})?"
            : $"{type.Apply(_rustDeclaringTypeNameVisitor.Value)}::new(&{json})?";
    }

    public string Accept(TArray type, string json, string field, int depth)
    {
        return $"{json}.as_array().unwrap().iter().map(|field| {type.ElementType.Apply(this, "field", "_temp", depth + 1)}).collect()".Replace(
            "?",
            ".unwrap()"
        );
    }

    public string Accept(TList type, string json, string field, int depth)
    {
        return $"{json}.as_array().unwrap().iter().map(|field| {type.ElementType.Apply(this, "field", "_temp", depth + 1)}).collect()".Replace(
            "?",
            ".unwrap()"
        );
    }

    public string Accept(TSet type, string json, string field, int depth)
    {
        return $"{json}.as_array().unwrap().iter().map(|field| {type.ElementType.Apply(this, "field", "_temp", depth + 1)}).collect()".Replace(
            "?",
            ".unwrap()"
        );
    }

    public string Accept(TMap type, string json, string field, int depth)
    {
        return $"std::collections::HashMap::from_iter({json}.as_array().unwrap().iter().map(|x| {{let array = x.as_array().unwrap();({type.KeyType.Apply(this, "array[0]", "", depth + 1)}, {type.ElementType.Apply(this, "array[1]", "", depth + 1)})}}).collect::<Vec<({type.KeyType.Apply(_rustDeclaringBoxTypeNameVisitor.Value)}, {type.ElementType.Apply(_rustDeclaringBoxTypeNameVisitor.Value)})>>())".Replace(
            "?",
            ".unwrap()"
        );
    }
}
