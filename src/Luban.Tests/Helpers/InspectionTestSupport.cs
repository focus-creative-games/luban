using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Luban.Diagnostics;
using Luban.Inspection;
using Luban.Pipeline;
using Luban.Schema;
using Luban.Tests.Helpers;
using Luban.Validator;
using Xunit;

namespace Luban.Tests.Helpers;

internal static class InspectionTestSupport
{
    public static InspectionSnapshot Clone(InspectionSnapshot snapshot) =>
        JsonSerializer
            .SerializeToNode(snapshot, DataInspection.JsonOptions)
            .Deserialize<InspectionSnapshot>(DataInspection.JsonOptions);

    public static void WithData(
        string fixture,
        Action<PipelineScope, GenerationContext, PipelineArguments, InspectionSnapshot> action,
        Dictionary<string, string> variants = null
    )
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var config = new GlobalConfigLoader().Load(
            Path.IsPathFullyQualified(fixture) ? fixture : TestPaths.FixtureConf(fixture)
        );
        using var scope = PipelineScope.Create(new());
        using var entered = scope.Enter();
        scope.Config = config;
        var args = new PipelineArguments
        {
            Target = "server",
            Config = config,
            SchemaCollector = "default",
            Variants = variants ?? new(),
            OutputTables = new(),
            CodeTargets = new(),
            DataTargets = new(),
            IncludeTags = new(),
            ExcludeTags = new(),
        };
        scope.Validation.Start(args);
        var ctx = SchemaCompilation.Compile(args);
        scope.Validation.SchemaReady(ctx);
        ctx.LoadDatas();
        new DataValidatorContext(ctx.Assembly).ValidateTables(ctx.Tables);
        scope.Validation.Complete();
        action(scope, ctx, args, DataInspection.Capture(ctx, scope.Validation.Scope));
    }
}
