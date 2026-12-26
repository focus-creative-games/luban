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
public class RunProfileTests
{
    [Fact]
    public void ProfilesLoadFromConfigAndOverlayDoesNotMutateThem()
    {
        using var ws = ValidationReportTests.Fixture("<var name=\"hp\" type=\"int\"/>", "[{\"id\":1,\"hp\":5}]");
        var path = Path.Combine(ws.Root, "luban.conf");
        var json = JsonNode.Parse(File.ReadAllText(path));
        json["profiles"] = JsonNode.Parse(
            "{\"ci\":{\"target\":\"server\",\"requiredChecks\":[\"type\",\"index\"],\"variants\":{\"default\":\"en\"},\"xargs\":{\"pathValidator.rootDir\":\"assets\"}}}"
        );
        File.WriteAllText(path, json.ToJsonString());
        var config = new GlobalConfigLoader().Load(path);
        var named = RunProfileResolver.Resolve(config, "ci");
        var merged = RunProfileResolver.Overlay(
            named,
            RunProfileResolver.FromJson("{\"variants\":{\"Item.name\":\"zh\"},\"requiredChecks\":[]}")
        );
        Assert.Equal("server", merged.Target);
        Assert.Equal(2, merged.Variants.Count);
        Assert.Single(named.Variants);
        Assert.Empty(merged.RequiredChecks);
        Assert.Equal(2, named.RequiredChecks.Count);
    }

    [Fact]
    public void InvalidStructuredRequirementsAreRejected()
    {
        var config = new GlobalConfigLoader().Load(TestPaths.FixtureConf("core"));
        Assert.Throws<LubanException>(() => RunProfileResolver.Xargs(config, new() { MaxDiagnostics = 0 }));
        Assert.Throws<LubanException>(() => RunProfileResolver.Xargs(config, new() { RequiredChecks = new() { "" } }));
        Assert.Throws<LubanException>(() =>
            RunProfileResolver.Xargs(config, new() { Xargs = new() { ["foo"] = null } })
        );
    }

    [Fact]
    public void ProfilePathsAndOverridesArePredictable()
    {
        var config = new GlobalConfigLoader().Load(TestPaths.FixtureConf("core"));
        config.Profiles["ci"] = new RunProfile
        {
            Target = "server",
            RequiredChecks = new() { "ref" },
            Xargs = new() { ["pathValidator.rootDir"] = "assets", ["l10n.textFile.path"] = "*@Data/texts.json" },
        };
        var profile = RunProfileResolver.Resolve(config, "ci");
        var options = RunProfileResolver.Xargs(config, profile);
        Assert.Equal(Path.GetFullPath(Path.Combine(config.ConfigDir, "assets")), options["pathValidator.rootDir"]);
        Assert.Equal(
            "*@" + Path.GetFullPath(Path.Combine(config.ConfigDir, "Data/texts.json")),
            options["l10n.textFile.path"]
        );
        var merged = RunProfileResolver.Overlay(profile, new() { RequiredChecks = new(), Target = "all" });
        Assert.Empty(merged.RequiredChecks);
        Assert.Equal("all", merged.Target);
        Assert.Throws<LubanException>(() => RunProfileResolver.Resolve(config, "missing"));
        Assert.Throws<LubanException>(() => RunProfileResolver.FromJson("{\"typo\":true}"));
    }
}
