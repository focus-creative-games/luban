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

[Collection("LubanPipeline")]
public class RecordEditorTests
{
    [Theory]
    [InlineData("json")]
    [InlineData("yml")]
    [InlineData("yaml")]
    [InlineData("xml")]
    [InlineData("csv")]
    [InlineData("tsv")]
    public void ReplaceRoundTripsThroughOriginalLoader(string format)
    {
        using var ws = Fixture(format);
        var input = Input(ws, format);
        var before = File.ReadAllText(input);
        var edit = Edit("replace", 1, "/name", JsonValue.Create("新,名称 \"quoted\"\n第二行"));
        var result = Run(ws, new[] { edit });
        Assert.True(result.Report.Ok, result.Report.ToJson());
        Assert.True(result.Result.Applied);
        Assert.Single(result.Result.Files);
        Assert.NotEqual(before, File.ReadAllText(input));
        var data = Load(ws);
        Assert.Equal(
            "新,名称 \"quoted\"\n第二行",
            data.Tables.Single().Records.Single(r => r.Key["id"].GetValue<int>() == 1).Value["name"].GetValue<string>()
        );
        Assert.Equal(
            "shield",
            data.Tables.Single().Records.Single(r => r.Key["id"].GetValue<int>() == 2).Value["name"].GetValue<string>()
        );
        Assert.Empty(Directory.GetFiles(ws.Root, ".luban-edit-*", SearchOption.AllDirectories));
    }

    [Theory]
    [InlineData("json")]
    [InlineData("yml")]
    [InlineData("yaml")]
    [InlineData("xml")]
    [InlineData("csv")]
    [InlineData("tsv")]
    public void AddAndRemoveRecords(string format)
    {
        using var ws = Fixture(format);
        var addition = Edit("addRecord", null, "", JsonNode.Parse("{\"id\":3,\"hp\":7,\"name\":\"new\"}"));
        if (format == "xml")
        {
            addition.SourceFile = "items/3.xml";
        }

        var result = Run(ws, new[] { Edit("removeRecord", 1), addition });
        Assert.True(result.Report.Ok, result.Report.ToJson());
        Assert.True(result.Result.Applied);
        var records = Load(ws).Tables.Single().Records;
        Assert.Equal(new[] { 2, 3 }, records.Select(r => r.Key["id"].GetValue<int>()).Order().ToArray());
        if (format == "xml")
        {
            Assert.False(File.Exists(Input(ws, format)));
        }
    }

    [Fact]
    public void DryRunAndValidationFailureLeaveAllFilesUnchanged()
    {
        using var ws = Fixture("json");
        var input = Input(ws, "json");
        var before = File.ReadAllBytes(input);
        var dryRun = Run(ws, new[] { Edit("replace", 1, "/hp", JsonValue.Create(8)) }, new() { DryRun = true });
        Assert.True(dryRun.Report.Ok, dryRun.Report.ToJson());
        Assert.False(dryRun.Result.Applied);
        Assert.Single(dryRun.Result.Files);
        Assert.Equal(before, File.ReadAllBytes(input));
        var invalid = Run(ws, new[] { Edit("replace", 1, "/hp", JsonValue.Create(999)) });
        Assert.False(invalid.Report.Ok);
        Assert.Contains(invalid.Report.Errors, e => e.Rule == "range");
        Assert.Equal(before, File.ReadAllBytes(input));
    }

    [Fact]
    public void JsonPreservesCommentsIgnoredRowsUnknownFieldsAndOtherVariants()
    {
        using var ws = Fixture("json");
        var schema = Path.Combine(ws.Root, "Defines", "schema.xml");
        File.WriteAllText(
            schema,
            File.ReadAllText(schema)
                .Replace(
                    "name=\"name\" type=\"string\"",
                    "name=\"name\" type=\"string\" alias=\"label\" variants=\"en,zh\""
                )
        );
        var input = Input(ws, "json");
        var original =
            "[\r\n // keep this comment\r\n {\"__tag__\":\"##\",\"broken\":true},\r\n {\"id\":1,\"hp\":5,\"label\":\"alias\",\"name@en\":\"English\",\"name@zh\":\"中文\",\"extra\":42},\r\n {\"id\":2,\"hp\":6,\"name\":\"shield\"}\r\n]\r\n";
        File.WriteAllText(input, original);
        var result = Run(
            ws,
            new[] { Edit("replace", 1, "/name", JsonValue.Create("Changed")) },
            variants: new() { ["default"] = "en" }
        );
        Assert.True(result.Report.Ok, result.Report.ToJson());
        Assert.Equal(original.Replace("\"English\"", "\"Changed\""), File.ReadAllText(input));
    }

    [Fact]
    public void InputSelectorDoesNotOverwriteOtherTablesOrWrapperMetadata()
    {
        using var ws = Fixture("json");
        var schema = Path.Combine(ws.Root, "Defines", "schema.xml");
        File.WriteAllText(schema, File.ReadAllText(schema).Replace("*@rows.json", "*payload.items@rows.json"));
        var input = Input(ws, "json");
        var array = File.ReadAllText(input);
        var original = "{\"meta\":{\"keep\":true},\"payload\":{\"items\":" + array + ",\"other\":[1,2,3]}}";
        File.WriteAllText(input, original);
        var result = Run(ws, new[] { Edit("replace", 1, "/hp", JsonValue.Create(8)) });
        Assert.True(result.Report.Ok, result.Report.ToJson());
        Assert.Equal(original.Replace("\"hp\":5", "\"hp\":8"), File.ReadAllText(input));
    }

    [Fact]
    public void YamlPreservesCommentsAndUnusedVariantOnScalarUpdates()
    {
        using var ws = Fixture("yml");
        var schema = Path.Combine(ws.Root, "Defines", "schema.xml");
        File.WriteAllText(
            schema,
            File.ReadAllText(schema)
                .Replace("name=\"name\" type=\"string\"", "name=\"name\" type=\"string\" variants=\"en,zh\"")
        );
        var input = Input(ws, "yml");
        var original =
            "# keep header\n- id: 1\n  hp: 5 # keep hp comment\n  name@en: English\n  name@zh: 中文\n  extra: retained\n- id: 2\n  hp: 6\n  name: shield\n";
        File.WriteAllText(input, original);
        var result = Run(
            ws,
            new[] { Edit("replace", 1, "/name", JsonValue.Create("Changed")) },
            variants: new() { ["default"] = "en" }
        );
        Assert.True(result.Report.Ok, result.Report.ToJson());
        Assert.Equal(original.Replace("English", "\"Changed\""), File.ReadAllText(input));
    }

    [Fact]
    public void ConflictingExpectedHashOrValueNeverWrites()
    {
        using var ws = Fixture("json");
        var input = Input(ws, "json");
        var before = File.ReadAllBytes(input);
        var badHash = Run(
            ws,
            new[] { Edit("replace", 1, "/hp", JsonValue.Create(8)) },
            new() { ExpectedFileHashes = new() { [input] = "wrong" } }
        );
        Assert.Contains(badHash.Report.Errors, e => e.Code == "error.edit.source_conflict");
        var edit = Edit("replace", 1, "/hp", JsonValue.Create(8));
        edit.CheckExpected = true;
        edit.Expected = JsonValue.Create(999);
        var badValue = Run(ws, new[] { edit });
        Assert.Contains(badValue.Report.Errors, e => e.Code == "error.data.preview_conflict");
        Assert.Equal(before, File.ReadAllBytes(input));
    }

    [Fact]
    public void SourceChangedAfterLoadingIsNotOverwritten()
    {
        using var ws = Fixture("json");
        var input = Input(ws, "json");
        var external = File.ReadAllText(input).Replace("sword", "external");
        var result = Run(ws, new[] { Edit("replace", 1, "/hp", JsonValue.Create(8)) }, beforeEdit: () =>
            File.WriteAllText(input, external)
        );
        Assert.Contains(result.Report.Errors, e => e.Code == "error.edit.source_conflict");
        Assert.Equal(external, File.ReadAllText(input));
    }

    [Fact]
    public void BinarySourceIsRejected()
    {
        using var ws = new TempWorkspace();
        CopyDirectory(TestPaths.Fixture("excel-header"), ws.Root);
        var input = Path.Combine(ws.Root, "Datas", "Test.xlsx");
        var bytes = File.ReadAllBytes(input);
        var edit = Edit("replace", 1, "/name", JsonValue.Create("changed"));
        edit.Table = "TbDemo";
        var result = Run(ws, new[] { edit }, target: "client");
        Assert.Contains(result.Report.Errors, e => e.Code == "error.edit.unsupported_source");
        Assert.Equal(bytes, File.ReadAllBytes(input));
    }

    [Fact]
    public void MultipleInputFilesRequireExplicitAdditionDestination()
    {
        using var ws = Fixture("xml");
        var result = Run(
            ws,
            new[] { Edit("addRecord", null, "", JsonNode.Parse("{\"id\":3,\"hp\":7,\"name\":\"new\"}")) }
        );
        Assert.False(result.Report.Ok);
        Assert.Contains(result.Report.Errors, e => e.Category == "cli");
        Assert.Equal(2, Directory.GetFiles(Path.Combine(ws.Root, "Data", "items")).Length);
    }

    [Fact]
    public void CommitFailureRollsBackEarlierFilesOnWindows()
    {
        if (!OperatingSystem.IsWindows())
        {
            return; // POSIX permits rename/unlink of an open file.
        }

        using var ws = Fixture("xml");
        var first = Input(ws, "xml");
        var second = Path.Combine(ws.Root, "Data", "items", "2.xml");
        var firstBytes = File.ReadAllBytes(first);
        var secondBytes = File.ReadAllBytes(second);
        using var locked = new FileStream(second, FileMode.Open, FileAccess.Read, FileShare.Read);
        var result = Run(
            ws,
            new[] { Edit("replace", 1, "/hp", JsonValue.Create(8)), Edit("replace", 2, "/hp", JsonValue.Create(9)) }
        );
        Assert.False(result.Result.Applied);
        Assert.Equal("rolledBack", result.Result.CommitState);
        Assert.False(result.Result.RecoveryRequired);
        Assert.Contains(result.Report.Errors, e => e.Code == "error.edit.commit_failed");
        Assert.Equal(firstBytes, File.ReadAllBytes(first));
        Assert.Equal(secondBytes, File.ReadAllBytes(second));
    }

    [Fact]
    public void SequentialEditsCanSelectTheNewKeyAndNoOpDoesNotWrite()
    {
        using var ws = Fixture("json");
        var input = Input(ws, "json");
        var before = File.ReadAllBytes(input);
        var noop = Run(ws, new[] { Edit("replace", 1, "/hp", JsonValue.Create(5)) });
        Assert.True(noop.Report.Ok, noop.Report.ToJson());
        Assert.True(noop.Result.NoChanges);
        Assert.False(noop.Result.Applied);
        Assert.Equal(before, File.ReadAllBytes(input));
        var renamed = Run(
            ws,
            new[] { Edit("replace", 1, "/id", JsonValue.Create(10)), Edit("replace", 10, "/hp", JsonValue.Create(8)) }
        );
        Assert.True(renamed.Report.Ok, renamed.Report.ToJson());
        var record = Load(ws).Tables.Single().Records.Single(r => r.Key["id"].GetValue<int>() == 10);
        Assert.Equal(8, record.Value["hp"].GetValue<int>());
    }

    [Fact]
    public void DuplicateKeyAndMixedBinaryBatchCannotPartiallyApply()
    {
        using var ws = Fixture("json");
        var input = Input(ws, "json");
        var before = File.ReadAllBytes(input);
        var duplicate = Run(ws, new[] { Edit("replace", 1, "/id", JsonValue.Create(2)) });
        Assert.False(duplicate.Report.Ok);
        Assert.Equal(before, File.ReadAllBytes(input));
        var schema = Path.Combine(ws.Root, "Defines", "schema.xml");
        File.WriteAllText(
            schema,
            File.ReadAllText(schema)
                .Replace(
                    "</module>",
                    "<bean name=\"Demo\"><var name=\"id\" type=\"int\"/><var name=\"name\" type=\"string\"/></bean><table name=\"TbBinary\" value=\"Demo\" input=\"Sheet1@binary.xlsx\"/></module>"
                )
        );
        var binary = Path.Combine(ws.Root, "Data", "binary.xlsx");
        File.Copy(Path.Combine(TestPaths.Fixture("excel-header"), "Datas", "Test.xlsx"), binary);
        var binaryBytes = File.ReadAllBytes(binary);
        var binaryEdit = Edit("replace", 1, "/name", JsonValue.Create("changed"));
        binaryEdit.Table = "TbBinary";
        var badSource = Run(ws, new[] { Edit("replace", 1, "/hp", JsonValue.Create(8)), binaryEdit });
        Assert.False(badSource.Report.Ok);
        Assert.Contains(badSource.Report.Errors, e => e.Code == "error.edit.unsupported_source");
        Assert.Equal(before, File.ReadAllBytes(input));
        Assert.Equal(binaryBytes, File.ReadAllBytes(binary));
    }

    [Fact]
    public void NestedMapSetAndPolymorphicValuesWriteWithoutLosingUnknownMembers()
    {
        using var ws = new TempWorkspace();
        CopyDirectory(TestPaths.Fixture("core"), ws.Root);
        var input = Path.Combine(ws.Root, "Data", "item.json");
        var raw = JsonNode.Parse(File.ReadAllText(input));
        raw[0]["shape"]["custom"] = "keep nested metadata";
        File.WriteAllText(input, raw.ToJsonString());
        var map = Edit("replace", 1, "/attrs/0/1", JsonValue.Create(99));
        map.Table = "TbItem";
        var shape = Edit("replace", 1, "/shape/radius", JsonValue.Create(8.5));
        shape.Table = "TbItem";
        var set = Edit("replace", 1, "/flags", JsonNode.Parse("[3,2]"));
        set.Table = "TbItem";
        var result = Run(ws, new[] { map, shape, set });
        Assert.True(result.Report.Ok, result.Report.ToJson());
        var updated = JsonNode.Parse(File.ReadAllText(input));
        Assert.Equal("keep nested metadata", updated[0]["shape"]["custom"].GetValue<string>());
        Assert.Equal("Circle", updated[0]["shape"]["$type"].GetValue<string>());
        Assert.Equal(99, updated[0]["attrs"][0][1].GetValue<int>());
        Assert.Equal(8.5, updated[0]["shape"]["radius"].GetValue<double>());
    }

    [Fact]
    public void RemovingReferencedRecordFailsWithoutTouchingAnyInput()
    {
        using var ws = new TempWorkspace();
        CopyDirectory(TestPaths.Fixture("validators/ref/pass"), ws.Root);
        var files = Directory.GetFiles(Path.Combine(ws.Root, "Data")).ToDictionary(p => p, File.ReadAllBytes);
        var remove = Edit("removeRecord", 1);
        remove.Table = "TbItem";
        var result = Run(ws, new[] { remove });
        Assert.False(result.Report.Ok);
        Assert.Contains(result.Report.Errors, e => e.Rule == "ref");
        foreach (var file in files)
        {
            Assert.Equal(file.Value, File.ReadAllBytes(file.Key));
        }
    }

    [Fact]
    public void CancellationImmediatelyBeforeCommitLeavesInputsUnchanged()
    {
        using var ws = Fixture("json");
        var input = Input(ws, "json");
        var bytes = File.ReadAllBytes(input);
        int checks = 0;
        var result = Run(ws, new[] { Edit("replace", 1, "/hp", JsonValue.Create(8)) }, cancellationRequested: () =>
            ++checks >= 2
        );
        Assert.False(result.Result.Applied);
        Assert.Equal("notStarted", result.Result.CommitState);
        Assert.Contains(result.Report.Errors, e => e.Code == "error.edit.cancelled");
        Assert.Equal(bytes, File.ReadAllBytes(input));
    }

    [Fact]
    public void Utf8BomAndLineEndingsArePreserved()
    {
        using var ws = Fixture("json");
        var input = Input(ws, "json");
        var original =
            "[\r\n{\"id\":1,\"hp\":5,\"name\":\"sword\"},\r\n{\"id\":2,\"hp\":6,\"name\":\"shield\"}\r\n]\r\n";
        File.WriteAllBytes(input, Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(original)).ToArray());
        var result = Run(ws, new[] { Edit("replace", 1, "/hp", JsonValue.Create(8)) });
        Assert.True(result.Report.Ok, result.Report.ToJson());
        Assert.Equal(
            Encoding
                .UTF8.GetPreamble()
                .Concat(Encoding.UTF8.GetBytes(original.Replace("\"hp\":5", "\"hp\":8")))
                .ToArray(),
            File.ReadAllBytes(input)
        );
    }

    [Fact]
    public void YamlAnchorsAreRefusedWithoutLosingSourceSyntax()
    {
        using var ws = Fixture("yml");
        var input = Input(ws, "yml");
        var original = "- &first {id: 1, hp: 5, name: sword}\n- {id: 2, hp: 6, name: shield}\n";
        File.WriteAllText(input, original);
        var result = Run(ws, new[] { Edit("replace", 1, "/hp", JsonValue.Create(8)) });
        Assert.Contains(result.Report.Errors, e => e.Code == "error.edit.unsupported_source");
        Assert.Equal(original, File.ReadAllText(input));
    }

    [Fact]
    public void YamlStructuralChangesPreserveOrdinaryUnknownScalarTypes()
    {
        using var ws = Fixture("yml");
        var input = Input(ws, "yml");
        File.WriteAllText(
            input,
            File.ReadAllText(input)
                .Replace("  name: sword", "  name: sword\n  extra: {enabled: true, count: 42, literal: 'true'}")
        );
        var result = Run(ws, new[] { Edit("removeRecord", 2) });
        Assert.True(result.Report.Ok, result.Report.ToJson());
        var output = JsonNode.Parse(File.ReadAllText(input)); // The rewritten YAML collection uses flow JSON syntax.
        Assert.True(output[0]["extra"]["enabled"].GetValue<bool>());
        Assert.Equal(42, output[0]["extra"]["count"].GetValue<int>());
        Assert.Equal("true", output[0]["extra"]["literal"].GetValue<string>());
    }

    [Theory]
    [InlineData("json")]
    [InlineData("yml")]
    [InlineData("yaml")]
    [InlineData("xml")]
    [InlineData("csv")]
    [InlineData("tsv")]
    public void StandaloneAdditionAndDeletionChangeCollectionCardinality(string format)
    {
        using var ws = Fixture(format);
        var add = Edit("addRecord", null, "", JsonNode.Parse("{\"id\":3,\"hp\":7,\"name\":\"new\"}"));
        if (format == "xml")
        {
            add.SourceFile = "items/3.xml";
        }

        var added = Run(ws, new[] { add });
        Assert.True(added.Report.Ok, added.Report.ToJson());
        Assert.Equal(3, Load(ws).Tables.Single().Records.Count);
        var removed = Run(ws, new[] { Edit("removeRecord", 1) });
        Assert.True(removed.Report.Ok, removed.Report.ToJson());
        Assert.Equal(new[] { 2, 3 }, Load(ws).Tables.Single().Records.Select(r => r.Key["id"].GetValue<int>()).Order());
    }

    [Fact]
    public void EmptyCollectionHasAnUnambiguousAdditionDestination()
    {
        using var ws = Fixture("json");
        File.WriteAllText(Input(ws, "json"), "[]");
        var result = Run(
            ws,
            new[] { Edit("addRecord", null, "", JsonNode.Parse("{\"id\":3,\"hp\":7,\"name\":\"new\"}")) }
        );
        Assert.True(result.Report.Ok, result.Report.ToJson());
        Assert.Equal(3, Assert.Single(Load(ws).Tables.Single().Records).Key["id"].GetValue<int>());
    }

    [Fact]
    public void VirtualDirectoryOrderingMatchesTheRealLoaderBeforeSaving()
    {
        using var ws = Fixture("xml");
        var schema = Path.Combine(ws.Root, "Defines", "schema.xml");
        File.WriteAllText(
            schema,
            File.ReadAllText(schema).Replace("<table name=", "<table mode=\"list\" index=\"\" name=")
        );
        var addition = Edit("addRecord", null, "", JsonNode.Parse("{\"id\":3,\"hp\":7,\"name\":\"new\"}"));
        addition.SourceFile = "items/0.xml"; // Sorts before existing files; an unindexed list cannot silently be reordered.
        var result = Run(ws, new[] { addition });
        Assert.False(result.Report.Ok);
        Assert.Contains(result.Report.Errors, e => e.Code == "error.edit.roundtrip_mismatch");
        Assert.False(File.Exists(Path.Combine(ws.Root, "Data", "items", "0.xml")));
        Assert.Equal(2, Load(ws).Tables.Single().Records.Count);
    }

    internal static TempWorkspace Fixture(string format)
    {
        var ws = ValidationReportTests.Fixture(
            "<var name=\"hp\" type=\"int#(range=[1,10])\"/><var name=\"name\" type=\"string\"/>",
            "[]"
        );
        var schema = Path.Combine(ws.Root, "Defines", "schema.xml");
        string input =
            format == "xml" ? "items"
            : format is "csv" or "tsv" ? "rows." + format
            : "*@rows." + format;
        File.WriteAllText(schema, File.ReadAllText(schema).Replace("*@row.json", input));
        File.Delete(Path.Combine(ws.Root, "Data", "row.json"));
        if (format == "xml")
        {
            Directory.CreateDirectory(Path.Combine(ws.Root, "Data", "items"));
            File.WriteAllText(
                Path.Combine(ws.Root, "Data", "items", "1.xml"),
                "<data><id>1</id><hp>5</hp><name>sword</name><!-- keep --><extra>retained</extra></data>"
            );
            File.WriteAllText(
                Path.Combine(ws.Root, "Data", "items", "2.xml"),
                "<data><id>2</id><hp>6</hp><name>shield</name></data>"
            );
        }
        else
        {
            File.WriteAllText(
                Input(ws, format),
                format switch
                {
                    "json" => "[{\"id\":1,\"hp\":5,\"name\":\"sword\"},{\"id\":2,\"hp\":6,\"name\":\"shield\"}]",
                    "yml" or "yaml" => "- id: 1\n  hp: 5\n  name: sword\n- id: 2\n  hp: 6\n  name: shield\n",
                    "csv" => "##,id,hp,name\r\n,1,5,sword\r\n,2,6,shield\r\n",
                    "tsv" => "##\tid\thp\tname\n\t1\t5\tsword\n\t2\t6\tshield\n",
                    _ => throw new ArgumentException(format),
                }
            );
        }

        return ws;
    }

    private static string Input(TempWorkspace ws, string format) =>
        Path.Combine(ws.Root, "Data", format == "xml" ? "items/1.xml" : "rows." + format);

    private static RecordEdit Edit(string op, int? key = null, string path = "", JsonNode value = null) =>
        new()
        {
            Op = op,
            Table = "TbRow",
            Key = key.HasValue ? JsonValue.Create(key.Value) : null,
            Path = path,
            Value = value,
        };

    internal static (RecordEditResult Result, DiagnosticReport Report) Run(
        TempWorkspace ws,
        IReadOnlyList<RecordEdit> edits,
        RecordEditOptions options = null,
        Dictionary<string, string> variants = null,
        Action beforeEdit = null,
        string target = "server",
        Func<bool> cancellationRequested = null
    )
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var config = new GlobalConfigLoader().Load(Path.Combine(ws.Root, "luban.conf"));
        var scope = RunSession.Create(new());
        scope.Config = config;
        var args = new PipelineArguments
        {
            Config = config,
            Target = target,
            SchemaCollector = "default",
            Variants = variants ?? new(),
            IncludeTags = new(),
            ExcludeTags = new(),
            OutputTables = new(),
            CodeTargets = new(),
            DataTargets = new(),
        };
        RecordEditor.Begin(args, scope.SourceFiles);
        scope.Validation.Start(args);
        var ctx = SchemaCompilation.Compile(args, scope);
        scope.Validation.SchemaReady(ctx);
        ctx.LoadDatas();
        new DataValidatorContext(ctx).ValidateTables(ctx.Tables);
        scope.Validation.Complete();
        var snapshot = DataInspection.Capture(ctx, scope.Validation.Scope);
        beforeEdit?.Invoke();
        return RecordEditor.Run(
            scope,
            ctx,
            args,
            snapshot,
            edits,
            options,
            cancellationRequested: cancellationRequested
        );
    }

    private static InspectionSnapshot Load(TempWorkspace ws)
    {
        InspectionSnapshot result = null;
        InspectionTestSupport.WithData(Path.Combine(ws.Root, "luban.conf"), (_, _, _, snapshot) => result = snapshot);
        return result;
    }

    private static void CopyDirectory(string source, string destination)
    {
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(destination, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            File.Copy(file, target);
        }
    }
}
