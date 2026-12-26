using Luban.CodeFormat;
using Luban.Tmpl;

namespace Luban.CodeTarget;

/// <summary>Immutable dependencies for one generation target; never shared as a current target.</summary>
public sealed record CodeTargetContext(
    string Name,
    GenerationContext Data,
    EnvManager Options,
    CodeFormatManager CodeFormat,
    TemplateManager Templates
);
