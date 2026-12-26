using Luban.Diagnostics;
using Luban.Tests.Helpers;
using Xunit;

namespace Luban.Tests.Integration;

[Collection("LubanPipeline")]
public class ValidationReportTests
{
    [Theory]
    [InlineData("range", "range")]
    [InlineData("ref", "ref")]
    [InlineData("set", "set")]
    [InlineData("size", "size")]
    [InlineData("regex", "regex")]
    [InlineData("not_default", "not-default")]
    [InlineData("index", "index")]
    public void BuiltinFailuresHaveEvidence(string fixture, string rule)
    {
        var report = Run($"validators/{fixture}/fail");
        Assert.False(report.Ok);
        Assert.True(report.Validation.Completed);
        Assert.False(report.Validation.ValidationPassed);
        var item = Assert.Single(report.Errors);
        Assert.Equal(rule, item.Rule);
        Assert.NotEmpty(item.Table);
        Assert.NotEmpty(item.FieldPath);
        Assert.NotNull(item.RecordKey);
        Assert.NotNull(item.ActualValue);
        Assert.NotNull(item.Expected);
        Assert.EndsWith(".json", item.Source.File);
        Assert.StartsWith("$[0]", item.Source.Path);
        Assert.Equal("failed", Check(report, rule).Status);
        Assert.Equal(1, Check(report, rule).Failures);
    }

    [Fact]
    public void MissingPathRootIsSkippedAndRequiredCheckFails()
    {
        var report = Run("validators/path/pass", new() { ["validation.requiredChecks"] = "path" });
        Assert.False(report.Ok);
        Assert.Equal("skipped", Check(report, "path").Status);
        Assert.Equal("missing_path_root", Check(report, "path").Reason);
        Assert.Contains("path", report.Validation.RequiredChecksMissing);
        Assert.Single(report.Errors, e => e.Code == "error.validation.required_check_missing");
    }

    [Fact]
    public void RequiredUnknownAndInapplicableChecksCannotPass()
    {
        var report = Run("validators/range/pass", new() { ["validation.requiredChecks"] = "range,regex,typo" });
        Assert.Equal("passed", Check(report, "range").Status);
        Assert.Equal("notApplicable", Check(report, "regex").Status);
        Assert.Equal(new[] { "regex", "typo" }, report.Validation.RequiredChecksMissing);
    }

    [Fact]
    public void MissingTextProviderIsReported()
    {
        var report = Run("l10n");
        Assert.Equal("skipped", Check(report, "text").Status);
        Assert.Equal("missing_text_provider", Check(report, "text").Reason);
    }

    [Fact]
    public void ScopeCountsTagFilteringAndUncheckedRows()
    {
        using var ws = Fixture(
            "<var name=\"hp\" type=\"int#(range=[1,10])\"/>",
            "[{\"id\":1,\"hp\":999,\"__tag__\":\"unchecked\"},{\"id\":2,\"hp\":999,\"__tag__\":\"debug\"},{\"id\":3,\"hp\":5}]"
        );
        var report = LubanRunner
            .Run(
                Path.Combine(ws.Root, "luban.conf"),
                forceLoadTableDatas: true,
                excludeTags: new[] { "debug" },
                extraOptions: new() { ["validation.requiredChecks"] = "range" }
            )
            .Report;
        Assert.Equal(3, report.Validation.Scope.LoadedRecords);
        Assert.Equal(1, report.Validation.Scope.FilteredRecords);
        Assert.Equal(1, report.Validation.Scope.UncheckedRecords);
        Assert.Equal(1, report.Validation.Scope.ValidatedRecords);
        Assert.Equal("skipped", Check(report, "range").Status);
        Assert.Equal(1, Check(report, "range").Executed);
        Assert.Equal(1, Check(report, "range").Skipped);
        Assert.False(report.Validation.RequirementsSatisfied);
    }

    [Fact]
    public void TextConversionDoesNotSuppressKeyValidation()
    {
        using var ws = Fixture("<var name=\"hp\" type=\"text\"/>", "[{\"id\":1,\"hp\":\"missing\"}]");
        var texts = Path.Combine(ws.Root, "texts.json");
        File.WriteAllText(texts, "[{\"key\":\"valid\",\"en\":\"Valid text\"}]");
        var report = LubanRunner
            .Run(
                Path.Combine(ws.Root, "luban.conf"),
                forceLoadTableDatas: true,
                extraOptions: new()
                {
                    ["l10n.provider"] = "default",
                    ["l10n.textFile.path"] = "*@" + texts,
                    ["l10n.textFile.keyFieldName"] = "key",
                    ["l10n.textFile.languageFieldName"] = "en",
                    ["l10n.convertTextKeyToValue"] = "true",
                }
            )
            .Report;
        Assert.Contains(report.Errors, e => e.Code == "error.validator.text.invalid_key");
        Assert.Equal("failed", Check(report, "text").Status);
    }

    [Fact]
    public void NestedValuesAreVisitedOnceAndTruncationPreservesCounts()
    {
        using var ws = Fixture(
            "<var name=\"hp\" type=\"(list#sep=|),int#(range=[1,10])\"/>",
            "[{\"id\":1,\"hp\":[99,98,97]}]"
        );
        var report = LubanRunner
            .Run(
                Path.Combine(ws.Root, "luban.conf"),
                forceLoadTableDatas: true,
                extraOptions: new() { ["validation.maxDiagnostics"] = "2" }
            )
            .Report;
        Assert.Equal(3, Check(report, "range").Executed);
        Assert.Equal(3, Check(report, "range").Failures);
        Assert.Equal(3, report.Validation.TotalDiagnostics);
        Assert.Equal(1, report.Validation.OmittedDiagnostics);
        Assert.True(report.Validation.Truncated);
        Assert.Equal(new[] { "hp[0]", "hp[1]" }, report.Errors.Select(e => e.FieldPath));
        Assert.Equal(1, report.Validation.Scope.LoadedRecords);
        Assert.Equal(1, report.Validation.Scope.ValidatedRecords);
    }

    [Fact]
    public void ParseFailureLeavesRulesBlocked()
    {
        using var ws = Fixture("<var name=\"hp\" type=\"int#(range=[1,10])\"/>", "[{\"id\":1,\"hp\":\"bad\"}]");
        var report = LubanRunner
            .Run(Path.Combine(ws.Root, "luban.conf"), forceLoadTableDatas: true, throwOnError: false)
            .Report;
        Assert.False(report.Validation.Completed);
        Assert.Equal("failed", Check(report, "type").Status);
        Assert.Equal("blocked", Check(report, "range").Status);
        Assert.Contains(report.Errors, e => e.Code == "error.data.parse_failed");
    }

    [Fact]
    public void DuplicatePrimaryKeyIncludesBothLocations()
    {
        using var ws = Fixture("<var name=\"hp\" type=\"int\"/>", "[{\"id\":1,\"hp\":1},{\"id\":1,\"hp\":2}]");
        var report = LubanRunner
            .Run(Path.Combine(ws.Root, "luban.conf"), forceLoadTableDatas: true, throwOnError: false)
            .Report;
        var error = Assert.Single(report.Errors, e => e.Code == "error.data.duplicate_key");
        Assert.Equal("$[1][\"id\"]", error.Source.Path);
        Assert.Equal("$[0][\"id\"]", Assert.Single(error.RelatedLocations).Path);
        Assert.Equal("failed", Check(report, "index").Status);
        Assert.Equal("passed", Check(report, "type").Status);
    }

    [Fact]
    public void CompoundDuplicateKeysRetainEveryFieldLocation()
    {
        using var ws = Fixture("<var name=\"hp\" type=\"int\"/>", "[{\"id\":1,\"hp\":2},{\"id\":1,\"hp\":2}]");
        var schema = Path.Combine(ws.Root, "Defines", "schema.xml");
        File.WriteAllText(
            schema,
            File.ReadAllText(schema).Replace("<table name=", "<table mode=\"list\" index=\"id+hp\" name=")
        );
        var report = LubanRunner
            .Run(Path.Combine(ws.Root, "luban.conf"), forceLoadTableDatas: true, throwOnError: false)
            .Report;
        var error = Assert.Single(report.Errors, e => e.Code == "error.data.duplicate_key");
        var key = Assert.IsType<Dictionary<string, object>>(error.ActualValue);
        Assert.Equal(1, key["id"]);
        Assert.Equal(2, key["hp"]);
        Assert.Equal("$[1][\"id\"]", error.Source.Path);
        Assert.Equal(3, error.RelatedLocations.Count);
        Assert.Contains(error.RelatedLocations, s => s.Path == "$[0][\"hp\"]");
    }

    [Fact]
    public void SchemaOnlyDoesNotClaimDataValidationCompleted()
    {
        var report = LubanRunner.Run(TestPaths.FixtureConf("validators/range/pass")).Report;
        Assert.False(report.Validation.Completed);
        Assert.Equal("passed", Check(report, "schema").Status);
        Assert.Equal("blocked", Check(report, "range").Status);
    }

    internal static TempWorkspace Fixture(string fields, string data)
    {
        var ws = new TempWorkspace();
        Directory.CreateDirectory(Path.Combine(ws.Root, "Defines"));
        Directory.CreateDirectory(Path.Combine(ws.Root, "Data"));
        File.Copy(TestPaths.FixtureConf("validators/range/pass"), Path.Combine(ws.Root, "luban.conf"));
        File.WriteAllText(
            Path.Combine(ws.Root, "Defines", "schema.xml"),
            $"<module name=\"\"><bean name=\"Row\"><var name=\"id\" type=\"int\"/>{fields}</bean><table name=\"TbRow\" value=\"Row\" input=\"*@row.json\"/></module>"
        );
        File.WriteAllText(Path.Combine(ws.Root, "Data", "row.json"), data);
        return ws;
    }

    private static DiagnosticReport Run(string fixture, Dictionary<string, string> options = null) =>
        LubanRunner.Run(TestPaths.FixtureConf(fixture), forceLoadTableDatas: true, extraOptions: options).Report;

    private static ValidationCheck Check(DiagnosticReport report, string name) =>
        Assert.Single(report.Validation.Checks, c => c.Name == name);
}
