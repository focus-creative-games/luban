using System.Text.Json.Nodes;
using Luban.CustomBehaviour;
using Luban.Types;

namespace Luban.Inspection;

[AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
public sealed class TextDataEditorAttribute : BehaviourBaseAttribute
{
    public TextDataEditorAttribute(string name)
        : base(name) { }
}

public sealed class TextRecordMutation
{
    public RecordOrigin Origin { get; init; }
    public TBean Type { get; init; }
    public JsonObject Before { get; init; }
    public JsonObject After { get; init; }
}

public interface ITextDataEditor
{
    /// <summary>Returns candidate bytes (null deletes a single-record file); never performs I/O.</summary>
    byte[] Rewrite(byte[] original, IReadOnlyList<TextRecordMutation> mutations);
}
