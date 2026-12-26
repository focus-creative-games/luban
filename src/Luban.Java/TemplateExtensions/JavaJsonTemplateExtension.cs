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
using Luban.Java.TypeVisitors;
using Luban.TemplateExtensions;
using Luban.Types;
using Scriban.Runtime;

namespace Luban.Java.TemplateExtensions;

public class JavaJsonTemplateExtension : BoundTemplateExtension
{
    protected CodeTargetContext Context { get; }
    private readonly Lazy<JavaJsonUnderlyingDeserializeVisitor> _javaJsonUnderlyingDeserializeVisitor;

    public JavaJsonTemplateExtension(CodeTargetContext context)
    {
        Context = context;
        _javaJsonUnderlyingDeserializeVisitor = new(() => new JavaJsonUnderlyingDeserializeVisitor(context));
    }

    public string Deserialize(string fieldName, string jsonVar, TType type)
    {
        return type.Apply(_javaJsonUnderlyingDeserializeVisitor.Value, jsonVar, fieldName, 0);
    }

    public string DeserializeField(string fieldName, string jsonName, string jsonFieldName, TType type)
    {
        if (type.IsNullable)
        {
            return $"{{ if ({jsonName}.has(\"{jsonFieldName}\") && !{jsonName}.get(\"{jsonFieldName}\").isJsonNull()) {{ {type.Apply(_javaJsonUnderlyingDeserializeVisitor.Value, $"{jsonName}.get(\"{jsonFieldName}\")", fieldName, 0)} }} else {{ {fieldName} = null; }} }}";
        }
        else
        {
            return type.Apply(
                new TypeVisitors.JavaJsonUnderlyingDeserializeVisitor(Context),
                $"{jsonName}.get(\"{jsonFieldName}\")",
                fieldName,
                0
            );
        }
    }
}
