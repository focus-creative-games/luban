namespace Luban.Validator;

/// <summary>Resolved reference metadata shared by schema inspection and reverse lookup.</summary>
public sealed record ReferenceTarget(string Table, string Index, bool IgnoreDefault);

public interface IReferenceValidator
{
    IReadOnlyList<ReferenceTarget> Targets { get; }
}
