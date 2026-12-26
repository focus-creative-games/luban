// Copyright 2025 Code Philosophy

using System.Text.Json;
using Luban.Tests.Helpers;
using Xunit;

namespace Luban.Tests.Integration;

[Collection("LubanPipeline")]
public class DataLoaderTests
{
    [Fact]
    public void ExcelHeaderSchemaAndDataUseTheSpecifiedSheet()
    {
        using var ws = new TempWorkspace();
        LubanRunner.Run(
            TestPaths.FixtureConf("excel-header"),
            target: "client",
            codeTargets: new[] { "schema-json" },
            dataTargets: new[] { "json" },
            outputCodeDir: ws.CodeDir,
            outputDataDir: ws.DataDir);

        using var schema = JsonDocument.Parse(File.ReadAllText(Path.Combine(ws.CodeDir, "schema.json")));
        var bean = schema.RootElement.GetProperty("beans")[0];
        Assert.Equal("Demo", bean.GetProperty("name").GetString());
        var source = bean.GetProperty("source");
        Assert.Equal("Datas/Test.xlsx", source.GetProperty("file").GetString());
        Assert.Equal("Sheet1", source.GetProperty("sheet").GetString());

        using var data = JsonDocument.Parse(File.ReadAllText(Path.Combine(ws.DataDir, "tbdemo.json")));
        var row = Assert.Single(data.RootElement.EnumerateArray());
        Assert.Equal(1, row.GetProperty("id").GetInt32());
        Assert.Equal("selected", row.GetProperty("name").GetString());
    }

    [Theory]
    [InlineData("loaders/csv")]
    [InlineData("loaders/tsv")]
    [InlineData("loaders/json")]
    [InlineData("loaders/xml")]
    [InlineData("loaders/yml")]
    [InlineData("loaders/lua")]
    [InlineData("loaders/lit")]
    public void Loader_ExportsEquivalentJson(string fixture)
    {
        using var ws = new TempWorkspace();
        LubanRunner.Run(
            TestPaths.FixtureConf(fixture),
            dataTargets: new[] { "json" },
            outputDataDir: ws.DataDir);

        Assert.True(File.Exists(Path.Combine(ws.DataDir, "tbitem.json"))
                    || Directory.GetFiles(ws.DataDir, "*.json").Length > 0);

        // Normalize by loading through csharp
        LubanRunner.Run(
            TestPaths.FixtureConf(fixture),
            codeTargets: new[] { "cs-dotnet-json" },
            dataTargets: new[] { "json" },
            outputCodeDir: ws.CodeDir,
            outputDataDir: ws.DataDir);

        var tables = CsharpCompileHarness.LoadTables(ws.CodeDir, ws.DataDir, "cs-dotnet-json");
        var tbItem = CsharpCompileHarness.GetProp<object>(tables, "TbItem");
        var item = CsharpCompileHarness.Invoke(tbItem, "Get", 1);
        Assert.Equal("sword", CsharpCompileHarness.GetProp<string>(item, "Name"));
        Assert.Equal(100, CsharpCompileHarness.GetProp<int>(item, "Price"));
    }
}
