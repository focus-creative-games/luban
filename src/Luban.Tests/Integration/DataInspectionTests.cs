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
public class DataInspectionTests
{
    [Fact]
    public void UnionSubindexReferencesDiscloseEveryCandidate()
    {
        using var ws = ValidationReportTests.Fixture("", "[]");
        File.WriteAllText(
            Path.Combine(ws.Root, "Defines", "schema.xml"),
            """
            <module name="">
              <bean name="ScoreRow"><var name="uid" type="int"/><var name="stage" type="int"/><var name="score" type="int"/></bean>
              <bean name="Use"><var name="id" type="int"/><var name="uid" type="int#ref=uid@TbScore"/></bean>
              <table name="TbScore" value="ScoreRow" mode="list" index="uid+stage" input="*@score.json"/>
              <table name="TbUse" value="Use" input="*@use.json"/>
            </module>
            """
        );
        File.WriteAllText(
            Path.Combine(ws.Root, "Data", "score.json"),
            "[{\"uid\":1,\"stage\":1,\"score\":10},{\"uid\":1,\"stage\":2,\"score\":20}]"
        );
        File.WriteAllText(Path.Combine(ws.Root, "Data", "use.json"), "[{\"id\":1,\"uid\":1}]");
        WithData(Path.Combine(ws.Root, "luban.conf"), (_, _, _, snapshot) =>
        {
            var edge = Assert.Single(snapshot.References);
            Assert.True(edge.TargetAmbiguous);
            Assert.Null(edge.TargetKey);
            Assert.Equal(2, edge.TargetKeys.Count);
            var query = ReferenceInspection.Query(
                snapshot,
                new() { Table = "TbScore", Key = JsonNode.Parse("{\"uid\":1,\"stage\":1}") }
            );
            Assert.Equal(1, JsonSerializer.SerializeToNode(query)["total"].GetValue<int>());
        });
    }

    [Fact]
    public void QuerySupportsFiltersProjectionAndPagination()
    {
        WithData("core", (scope, ctx, args, snapshot) =>
        {
            var page = DataInspection.Query(
                snapshot,
                new DataQuery
                {
                    Table = "TbItem",
                    Limit = 1,
                    Fields = new() { "/name", "/attrs/0/1" },
                    Filters = new()
                    {
                        new DataFilter
                        {
                            Path = "/id",
                            Op = "ge",
                            Value = JsonValue.Create(1),
                        },
                    },
                }
            );
            Assert.Equal(2, page.Total);
            Assert.True(page.HasMore);
            var record = Assert.Single(page.Records);
            Assert.Equal("sword", record.Value["/name"].GetValue<string>());
            Assert.Equal("$[0][\"name\"]", record.Sources["/name"].Path);
            Assert.Equal(2, record.Sources.Count);
            Assert.Equal(2, DataInspection.Table(snapshot, "TbItem").Records.Count);
        });
    }

    [Fact]
    public void CompositeKeysSelectExactlyOneRecord()
    {
        WithData("core", (_, _, _, snapshot) =>
        {
            var page = DataInspection.Query(
                snapshot,
                new() { Table = "TbScore", Key = JsonNode.Parse("{\"uid\":1,\"stage\":2}") }
            );
            Assert.Equal(200, Assert.Single(page.Records).Value["score"].GetValue<int>());
            Assert.Throws<LubanException>(() =>
                DataInspection.Query(snapshot, new() { Table = "TbScore", Key = JsonValue.Create(1) })
            );
            Assert.Throws<LubanException>(() =>
                DataInspection.Query(snapshot, new() { Table = "TbItem", Key = JsonNode.Parse("{}") })
            );
            Assert.Throws<LubanException>(() =>
                DataInspection.Query(snapshot, new() { Table = "TbItem", Limit = 1001 })
            );
        });
    }

    [Fact]
    public void SchemaContainsResolvedTypesAndReferenceTargets()
    {
        WithData("validators/ref/pass", (_, _, _, snapshot) =>
        {
            Assert.Equal(3, snapshot.Schema.Version);
            var field = snapshot.Schema.Beans.Single(b => b.Name == "Reward").Fields.Single(f => f.Name == "item_id");
            Assert.Equal("int", field.ResolvedType.Kind);
            Assert.Equal("TbItem", Assert.Single(Assert.Single(field.ResolvedType.Validators).References).Table);
            Assert.NotNull(field.Source.File);
            Assert.True(snapshot.Schema.IncludesNonExported);
            var edge = Assert.Single(snapshot.References, e => e.FromKey["id"].GetValue<int>() == 10);
            Assert.Equal("/item_id", edge.Path);
            Assert.True(edge.Resolved);
            Assert.True(edge.Selected);
            Assert.Equal(1, edge.TargetKey["id"].GetValue<int>());
        });
    }

    [Fact]
    public void SelectedVariantUsesActualSourceProperty()
    {
        WithData(
            "variants",
            (_, _, _, snapshot) =>
            {
                var record = Assert.Single(DataInspection.Table(snapshot, "TbItem").Records);
                Assert.Equal("English", record.Value["name"].GetValue<string>());
                Assert.Equal("$[0][\"name@en\"]", record.Sources["/name"].Path);
                Assert.Equal(
                    "en",
                    snapshot
                        .Schema.Beans.Single(b => b.Name == "Item")
                        .Fields.Single(f => f.Name == "name")
                        .SelectedVariant
                );
            },
            new() { ["default"] = "en" }
        );
    }
}
