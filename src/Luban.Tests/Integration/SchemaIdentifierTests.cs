using Luban.Tests.Helpers;
using Xunit;

namespace Luban.Tests.Integration;

[Collection("LubanPipeline")]
public class SchemaIdentifierTests
{
    [Theory]
    [InlineData(false, "color\u200C", "U+200C")]
    [InlineData(false, "co\u200Dlor", "U+200D")]
    [InlineData(true, "\uFEFFcolor", "U+FEFF")]
    [InlineData(true, "co\u200Blor", "U+200B")]
    public void RejectsFormatCharactersInFieldNames(bool fromHeader, string name, string codePoint)
    {
        using var ws = new TempWorkspace();
        string fixture = Directory.CreateDirectory(Path.Combine(ws.Root, "fixture")).FullName;
        string conf = Path.Combine(fixture, "luban.conf");
        File.Copy(TestPaths.FixtureConf("core"), conf);
        string defines = Directory.CreateDirectory(Path.Combine(fixture, "Defines")).FullName;
        string data = Directory.CreateDirectory(Path.Combine(fixture, "Data")).FullName;

        string bean = fromHeader
            ? ""
            : $"""<bean name="Row"><var name="id" type="int"/><var name="{name}" type="string"/></bean>""";
        string headerSchema = fromHeader ? """ readSchemaFromFile="1" """ : "";
        File.WriteAllText(
            Path.Combine(defines, "schema.xml"),
            $"""
            <module name="">
                {bean}
                <table name="TbRow" value="Row" input="rows.csv"{headerSchema}/>
            </module>
            """
        );
        File.WriteAllText(Path.Combine(data, "rows.csv"), $"##var,id,{name}\n##type,int,string\n,1,blue\n");

        var result = LubanRunner.Run(
            conf,
            codeTargets: new[] { "schema-json" },
            outputCodeDir: ws.CodeDir,
            throwOnError: false
        );

        Assert.NotNull(result.Exception);
        string diagnostic = result.Exception.ToString();
        Assert.Contains(codePoint, diagnostic);
        Assert.Contains(fromHeader ? "rows.csv" : "schema.xml", diagnostic);
        Assert.Contains(fromHeader ? "R1C3" : "<var> @name", diagnostic);
        Assert.Empty(Directory.GetFiles(ws.CodeDir));
    }
}
