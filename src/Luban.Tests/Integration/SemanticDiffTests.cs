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
public class SemanticDiffTests
{
    [Fact]
    public void SnapshotEnvelopeRoundTripsAndRejectsMalformedInput()
    {
        using var ws = new TempWorkspace();
        var path = Path.Combine(ws.Root, "snapshot.json");
        WithData("core", (_, _, _, snapshot) =>
        {
            File.WriteAllText(path, AgentResult.Success("snapshot", snapshot).ToJson());
            Assert.False(SemanticDiff.Compare(snapshot, SemanticDiff.ReadSnapshot(path)).HasChanges);
            File.WriteAllText(path, "{\"version\":\"invalid\"}");
            Assert.Throws<LubanException>(() => SemanticDiff.ReadSnapshot(path));
        });
    }

    [Fact]
    public void SemanticDiffIgnoresKeyedRowOrderAndObjectPropertyOrder()
    {
        WithData("core", (_, _, _, before) =>
        {
            var after = Clone(before);
            DataInspection.Table(after, "TbItem").Records.Reverse();
            foreach (var record in DataInspection.Table(after, "TbItem").Records)
            {
                record.RecordIndex++;
            }

            Assert.False(SemanticDiff.Compare(before, after).HasChanges);
            DataInspection.Table(after, "TbItem").Records[0].Value["name"] = "changed";
            var diff = SemanticDiff.Compare(before, after);
            var change = Assert.Single(diff.Changes);
            Assert.Equal("/name", change.Path);
            Assert.Equal(2, change.Key["id"].GetValue<int>());
        });
    }

    [Fact]
    public void DiffDisclosesTruncationAndScopeChanges()
    {
        WithData("core", (_, _, _, before) =>
        {
            var after = Clone(before);
            after.Scope.TimeZone = "UTC";
            foreach (var record in DataInspection.Table(after, "TbItem").Records)
            {
                record.Value["name"] = "changed";
            }

            var diff = SemanticDiff.Compare(before, after, 1);
            Assert.True(diff.ScopeChanged);
            Assert.Equal(3, diff.TotalChanges);
            Assert.Equal(2, diff.OmittedChanges);
            Assert.Equal("scope", Assert.Single(diff.Changes).Kind);
            Assert.True(diff.Truncated);
        });
    }
}
