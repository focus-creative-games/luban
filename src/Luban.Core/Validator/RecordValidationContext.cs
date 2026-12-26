using Luban.Defs;

namespace Luban.Validator;

/// <summary>A stable record/field position passed to one set of rule invocations.</summary>
public sealed record RecordValidationContext(
    DefTable Table,
    Record Record,
    string FieldPath,
    string RecordPath,
    bool IsUnchecked
);
