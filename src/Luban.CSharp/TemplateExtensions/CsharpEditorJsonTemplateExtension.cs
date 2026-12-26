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
using Luban.CSharp.TypeVisitors;
using Luban.TemplateExtensions;
using Luban.Types;
using Scriban.Runtime;

namespace Luban.CSharp.TemplateExtensions;

public class CsharpEditorTemplateExtension : BoundTemplateExtension
{
    protected CodeTargetContext Context { get; }
    private readonly Lazy<EditorDeclaringTypeNameVisitor> _editorDeclaringTypeNameVisitor;
    private readonly Lazy<EditorInitValueVisitor> _editorInitValueVisitor;
    private readonly Lazy<EditorJsonLoad> _editorJsonLoad;
    private readonly Lazy<EditorJsonSave> _editorJsonSave;

    public CsharpEditorTemplateExtension(CodeTargetContext context)
    {
        Context = context;
        _editorDeclaringTypeNameVisitor = new(() => new EditorDeclaringTypeNameVisitor(context));
        _editorInitValueVisitor = new(() => new EditorInitValueVisitor(context));
        _editorJsonLoad = new(() => new EditorJsonLoad(context));
        _editorJsonSave = new(() => new EditorJsonSave(context));
    }

    public string DeclaringTypeName(TType type)
    {
        return type.Apply(_editorDeclaringTypeNameVisitor.Value);
    }

    public string Deserialize(string jsonName, string fieldName, TType type)
    {
        return $"{type.Apply(_editorJsonLoad.Value, jsonName, fieldName, 0)}";
    }

    public string Serialize(string jsonName, string jsonFieldName, string fieldName, TType type)
    {
        return $"{type.Apply(_editorJsonSave.Value, jsonName, jsonFieldName, fieldName, 0)}";
    }

    public bool IsRawNullable(TType type)
    {
        return type.Apply(IsRawNullableTypeVisitor.Ins);
    }

    public bool NeedInit(TType type)
    {
        return type.Apply(EditorNeedInitVisitor.Ins);
    }

    public string InitValue(TType type)
    {
        return type.Apply(_editorInitValueVisitor.Value);
    }
}
