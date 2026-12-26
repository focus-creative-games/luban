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
using Luban.Dart.TypeVisitors;
using Luban.TemplateExtensions;
using Luban.Types;
using Scriban.Runtime;

namespace Luban.Dart.TemplateExtensions;

class DartJsonTemplateExtension : BoundTemplateExtension
{
    protected CodeTargetContext Context { get; }
    private readonly Lazy<JsonUnderlyingDeserializeVisitor> _jsonUnderlyingDeserializeVisitor;

    public DartJsonTemplateExtension(CodeTargetContext context)
    {
        Context = context;
        _jsonUnderlyingDeserializeVisitor = new(() => new JsonUnderlyingDeserializeVisitor(context));
    }

    public string DeserializeField(string fieldName, string jsonVarName, string jsonFieldName, TType type)
    {
        if (type.IsNullable)
        {
            return $" if ({jsonVarName}.containsKey('{fieldName}')) {{ {type.Apply(_jsonUnderlyingDeserializeVisitor.Value,
                $"{jsonVarName}['{jsonFieldName}']"
                , fieldName, 0)}; }} else {{ {fieldName} = null; }}";
        }
        else
        {
            return $"{type.Apply(_jsonUnderlyingDeserializeVisitor.Value,
                $"{jsonVarName}['{jsonFieldName}']",
                fieldName, 0)};";
        }
    }
}
