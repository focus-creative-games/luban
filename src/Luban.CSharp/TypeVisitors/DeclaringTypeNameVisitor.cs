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

namespace Luban.CSharp.TypeVisitors;

public class DeclaringTypeNameVisitor : DecoratorFuncVisitor<string>
{
    protected CodeTargetContext Context { get; }
    private readonly Lazy<UnderlyingDeclaringTypeNameVisitor> _underlyingDeclaringTypeNameVisitor;

    public DeclaringTypeNameVisitor(CodeTargetContext context)
    {
        Context = context;
        _underlyingDeclaringTypeNameVisitor = new(() => new UnderlyingDeclaringTypeNameVisitor(context));
    }

    protected virtual ITypeFuncVisitor<string> UnderlyingVisitor => _underlyingDeclaringTypeNameVisitor.Value;

    public override string DoAccept(TType type)
    {
        return type.IsNullable && !type.Apply(IsRawNullableTypeVisitor.Ins)
            ? (type.Apply(UnderlyingVisitor) + "?")
            : type.Apply(UnderlyingVisitor);
    }

    public override string Accept(TArray type)
    {
        return $"{type.ElementType.Apply(this)}[]";
    }

    public override string Accept(TList type)
    {
        return $"{ConstStrings.ListTypeName}<{type.ElementType.Apply(this)}>";
    }

    public override string Accept(TSet type)
    {
        return $"{ConstStrings.HashSetTypeName}<{type.ElementType.Apply(this)}>";
    }

    public override string Accept(TMap type)
    {
        return $"{ConstStrings.HashMapTypeName}<{type.KeyType.Apply(this)}, {type.ValueType.Apply(this)}>";
    }
}
