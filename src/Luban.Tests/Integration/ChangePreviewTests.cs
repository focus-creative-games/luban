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

namespace Luban.Tests.Integration;

using static Luban.Tests.Helpers.InspectionTestSupport;

[Collection("LubanPipeline")]
public class ChangePreviewTests
{
    [Fact]
    public void PreviewValidatesAndDoesNotWriteInputs()
    {
        var input = Path.Combine(TestPaths.Fixture("validators/range/pass"), "Data", "row.json");
        var bytes = File.ReadAllBytes(input);
        WithData("validators/range/pass", (scope, ctx, args, snapshot) =>
        {
            var preview = ChangePreview.Run(
                scope,
                ctx,
                args,
                snapshot,
                scope.Validation.Report().Validation,
                new[]
                {
                    new ProposedChange
                    {
                        Table = "TbRow",
                        Key = JsonValue.Create(1),
                        Path = "/hp",
                        Value = JsonValue.Create(999),
                    },
                }
            );
            Assert.False(preview.Report.Ok);
            Assert.True(preview.Report.Validation.Completed);
            var error = Assert.Single(preview.Report.Errors);
            Assert.Equal("range", error.Rule);
            Assert.True(error.Source.Proposed);
            Assert.False(preview.Result.Applied);
            Assert.Equal(999, Assert.Single(preview.Result.Diff.Changes).After.GetValue<int>());
        });
        Assert.Equal(bytes, File.ReadAllBytes(input));
    }

    [Fact]
    public void RemovingReferencedRecordReturnsRefErrorsAndImpacts()
    {
        WithData("validators/ref/pass", (scope, ctx, args, snapshot) =>
        {
            var preview = ChangePreview.Run(
                scope,
                ctx,
                args,
                snapshot,
                scope.Validation.Report().Validation,
                new[]
                {
                    new ProposedChange
                    {
                        Op = "removeRecord",
                        Table = "TbItem",
                        Key = JsonValue.Create(1),
                    },
                }
            );
            Assert.False(preview.Report.Ok);
            Assert.Contains(preview.Report.Errors, e => e.Rule == "ref");
            Assert.Equal(1, preview.Result.TotalImpacts);
            Assert.Equal("TbReward", Assert.Single(preview.Result.Impacts).FromTable);
            Assert.Contains(preview.Result.Diff.Changes, c => c.Kind == "removed");
        });
    }

    [Theory]
    [InlineData("bad-type", "type")]
    [InlineData("duplicate-key", "index")]
    public void PreviewCannotPassWhenParsingOrIndexingFails(string scenario, string check)
    {
        WithData("validators/range/pass", (scope, ctx, args, snapshot) =>
        {
            var change =
                scenario == "bad-type"
                    ? new ProposedChange
                    {
                        Table = "TbRow",
                        Key = JsonValue.Create(1),
                        Path = "/hp",
                        Value = JsonValue.Create("bad"),
                    }
                    : new ProposedChange
                    {
                        Op = "addRecord",
                        Table = "TbRow",
                        Value = JsonNode.Parse("{\"id\":1,\"hp\":5}"),
                    };
            var preview = ChangePreview.Run(
                scope,
                ctx,
                args,
                snapshot,
                scope.Validation.Report().Validation,
                new[] { change }
            );
            Assert.False(preview.Report.Ok);
            Assert.False(preview.Report.Validation.Completed);
            Assert.Equal("failed", preview.Report.Validation.Checks.Single(c => c.Name == check).Status);
        });
    }

    [Fact]
    public void PreviewRoundTripsMapsSetsEnumsAndPolymorphicBeans()
    {
        WithData("core", (scope, ctx, args, snapshot) =>
        {
            var preview = ChangePreview.Run(
                scope,
                ctx,
                args,
                snapshot,
                scope.Validation.Report().Validation,
                new[]
                {
                    new ProposedChange
                    {
                        Table = "TbItem",
                        Key = JsonValue.Create(1),
                        Path = "/shape/radius",
                        Value = JsonValue.Create(8.5),
                    },
                }
            );
            Assert.True(preview.Report.Ok, preview.Report.ToJson());
            Assert.Equal("/shape/radius", Assert.Single(preview.Result.Diff.Changes).Path);
        });
    }

    [Fact]
    public void PreviewChecksExpectedValuesAndRejectsIgnoredFields()
    {
        WithData("core", (scope, ctx, args, snapshot) =>
        {
            var conflict = Assert.Throws<LubanException>(() =>
                ChangePreview.Run(
                    scope,
                    ctx,
                    args,
                    snapshot,
                    scope.Validation.Report().Validation,
                    new[]
                    {
                        new ProposedChange
                        {
                            Table = "TbItem",
                            Key = JsonValue.Create(1),
                            Path = "/name",
                            Value = JsonValue.Create("new"),
                            CheckExpected = true,
                            Expected = JsonValue.Create("wrong"),
                        },
                    }
                )
            );
            Assert.Equal("error.data.preview_conflict", conflict.Diagnostic.Code);
            var replacement = DataInspection.Table(snapshot, "TbItem").Records[0].Value.DeepClone();
            replacement["typo"] = 1;
            var preview = ChangePreview.Run(
                scope,
                ctx,
                args,
                snapshot,
                scope.Validation.Report().Validation,
                new[]
                {
                    new ProposedChange
                    {
                        Table = "TbItem",
                        Key = JsonValue.Create(1),
                        Value = replacement,
                    },
                }
            );
            Assert.False(preview.Report.Ok);
            Assert.Contains(preview.Report.Errors, e => e.Message.Contains("Unknown preview field"));
        });
    }
}
