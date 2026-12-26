using Luban.Schema;

namespace Luban.Inspection;

/// <summary>Structured process request, transported over stdin by MCP without shell quoting.</summary>
public sealed class InspectionRequest
{
    public string Mode { get; set; }
    public string Conf { get; set; }
    public string Profile { get; set; }
    public RunProfile Options { get; set; }
    public string Name { get; set; }
    public DataQuery Query { get; set; }
    public ReferenceQuery Reference { get; set; }
    public string Baseline { get; set; }
    public List<ProposedChange> Changes { get; set; }
    public List<RecordEdit> Edits { get; set; }
    public RecordEditOptions EditOptions { get; set; }

    /// <summary>Internal transport signal; checked before committing, never used as an output path.</summary>
    public string CancelFile { get; set; }
    public int? Limit { get; set; }
}
