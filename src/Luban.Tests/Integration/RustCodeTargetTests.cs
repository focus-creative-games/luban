using Luban.Tests.Helpers;
using Xunit;

namespace Luban.Tests.Integration;

[Collection("LubanPipeline")]
public class RustCodeTargetTests
{
    [Theory]
    [InlineData("rust-json")]
    [InlineData("rust-bin")]
    public void SameModuleNameUnderDifferentParentsProducesSeparateFiles(string target)
    {
        using var ws = new TempWorkspace();
        string fixture = Directory.CreateDirectory(Path.Combine(ws.Root, "fixture")).FullName;
        string conf = Path.Combine(fixture, "luban.conf");
        File.Copy(TestPaths.FixtureConf("core"), conf);
        Directory.CreateDirectory(Path.Combine(fixture, "Data"));
        string defines = Directory.CreateDirectory(Path.Combine(fixture, "Defines")).FullName;
        foreach (var (parent, suffix) in new[] { ("a", "A"), ("b", "B") })
        {
            File.WriteAllText(
                Path.Combine(defines, parent + ".xml"),
                $"""
                <module name="{parent}.common">
                    <bean name="Row{suffix}"><var name="id" type="int"/></bean>
                    <table name="Tb{suffix}" value="Row{suffix}" input="rows.json"/>
                </module>
                """
            );
        }

        LubanRunner.Run(conf, codeTargets: new[] { target }, outputCodeDir: ws.CodeDir);
        string src = Path.Combine(ws.CodeDir, "cfg", "src");
        foreach (var (parent, own, other) in new[] { ("a", "A", "B"), ("b", "B", "A") })
        {
            Assert.Contains("pub mod common;", File.ReadAllText(Path.Combine(src, parent, "mod.rs")));
            string module = File.ReadAllText(Path.Combine(src, parent, "common.rs"));
            Assert.Contains("pub struct Row" + own, module);
            Assert.Contains("pub struct Tb" + own, module);
            Assert.DoesNotContain("pub struct Row" + other, module);
        }
    }
}
