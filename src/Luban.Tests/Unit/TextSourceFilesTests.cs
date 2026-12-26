using System.Text;
using Luban.Diagnostics;
using Luban.Inspection;
using Luban.Tests.Helpers;
using Xunit;

namespace Luban.Tests.Unit;

public class TextSourceFilesTests
{
    [Fact]
    public void OverlayReadsDoNotTouchDiskOrChangeOriginalFingerprint()
    {
        using var ws = new TempWorkspace();
        var file = Path.Combine(ws.Root, "input.json");
        File.WriteAllText(file, "original");
        var sources = new TextSourceFiles { Enabled = true };
        using (var reader = new StreamReader(sources.OpenRead(file)))
        {
            Assert.Equal("original", reader.ReadToEnd());
        }

        var hash = sources.Find(file).Hash;
        sources.Overlay[file] = Encoding.UTF8.GetBytes("candidate");
        using (var reader = new StreamReader(sources.OpenRead(file)))
        {
            Assert.Equal("candidate", reader.ReadToEnd());
        }

        Assert.Equal("original", File.ReadAllText(file));
        Assert.Equal(hash, sources.Find(file).Hash);
        sources.Guard();
    }

    [Fact]
    public void ChangedOrDeletedInputFailsTheGuard()
    {
        using var ws = new TempWorkspace();
        var file = Path.Combine(ws.Root, "input.json");
        File.WriteAllText(file, "original");
        var sources = new TextSourceFiles { Enabled = true };
        sources.Capture(file);
        File.WriteAllText(file, "changed");
        Assert.Equal(
            "error.edit.source_conflict",
            Assert.Throws<LubanException>(() => sources.Guard()).Diagnostic.Code
        );
        File.Delete(file);
        Assert.Equal(
            "error.edit.source_conflict",
            Assert.Throws<LubanException>(() => sources.Guard()).Diagnostic.Code
        );
    }

    [Fact]
    public void DirectoryOverlayIncludesNewFilesAndOmitsDeletedFiles()
    {
        using var ws = new TempWorkspace();
        var original = Path.Combine(ws.DataDir, "old.json");
        var added = Path.Combine(ws.DataDir, "new.json");
        File.WriteAllText(original, "{}");
        var sources = new TextSourceFiles { Enabled = true };
        Assert.Single(sources.Resolve("TbRow", ws.Root, ws.DataDir, null));
        sources.Overlay[original] = null;
        sources.Overlay[added] = Encoding.UTF8.GetBytes("{}");
        Assert.Equal(added, Path.GetFullPath(Assert.Single(sources.Resolve("TbRow", ws.Root, ws.DataDir, null))));
        Assert.True(File.Exists(original));
        Assert.False(File.Exists(added));
    }
}
