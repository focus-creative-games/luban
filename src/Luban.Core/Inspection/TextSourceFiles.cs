using System.Security.Cryptography;
using Luban.Defs;
using Luban.Pipeline;
using Luban.Utils;

namespace Luban.Inspection;

public sealed class RecordOrigin
{
    public string File { get; set; }
    public string Format { get; set; }
    public string Selector { get; set; }
    public bool Collection { get; set; }

    /// <summary>Unfiltered source ordinal; CSV/TSV uses the logical file row, including headers.</summary>
    public int Index { get; set; }
}

public sealed record SourceInput(string Table, string Path, string Selector, bool Directory);

public sealed class SourceFileContent
{
    public string File { get; init; }
    public byte[] Bytes { get; init; }
    public string Hash { get; init; }
}

/// <summary>Opt-in source snapshots and in-memory overlays for a single editing operation.</summary>
public sealed class TextSourceFiles
{
    public static readonly string[] WritableFormats = { "json", "yml", "yaml", "xml", "csv", "tsv" };
    public static StringComparer PathComparer =>
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    private readonly object _gate = new();
    private readonly Dictionary<string, SourceFileContent> _files = new(PathComparer);
    private readonly List<SourceInput> _inputs = new();
    public bool Enabled { get; set; }
    public Dictionary<string, byte[]> Overlay { get; } = new(PathComparer);
    public IReadOnlyList<SourceInput> Inputs
    {
        get
        {
            lock (_gate)
            {
                return _inputs.ToList();
            }
        }
    }
    public IReadOnlyList<SourceFileContent> Files
    {
        get
        {
            lock (_gate)
            {
                return _files.Values.ToList();
            }
        }
    }

    public TextSourceFiles Fork()
    {
        lock (_gate)
        {
            var result = new TextSourceFiles { Enabled = Enabled };
            foreach (var pair in _files)
            {
                result._files.Add(
                    pair.Key,
                    new SourceFileContent
                    {
                        File = pair.Value.File,
                        Hash = pair.Value.Hash,
                        Bytes = pair.Value.Bytes.ToArray(),
                    }
                );
            }

            result._inputs.AddRange(_inputs);
            foreach (var pair in Overlay)
            {
                result.Overlay.Add(pair.Key, pair.Value?.ToArray());
            }

            return result;
        }
    }

    public static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    public static string FullPath(string file) => System.IO.Path.GetFullPath(file);

    public SourceFileContent Capture(string file)
    {
        file = FullPath(file);
        var bytes = System.IO.File.ReadAllBytes(file);
        var hash = Hash(bytes);
        lock (_gate)
        {
            if (_files.TryGetValue(file, out var existing))
            {
                if (existing.Hash != hash)
                {
                    throw RecordEditor.Error("source_conflict", $"Source changed during loading: {file}", file);
                }

                return existing;
            }
            return _files[file] = new SourceFileContent
            {
                File = file,
                Bytes = bytes,
                Hash = hash,
            };
        }
    }

    public Stream OpenRead(string file)
    {
        if (!Enabled)
        {
            return new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        }

        file = FullPath(file);
        if (Overlay.TryGetValue(file, out var bytes))
        {
            return bytes == null
                ? throw RecordEditor.Error("missing_source", $"Source removed by candidate: {file}", file)
                : new MemoryStream(bytes, false);
        }

        return new MemoryStream(Capture(file).Bytes, false);
    }

    public List<string> Resolve(string table, string baseDir, string spec, string selector)
    {
        var full = FullPath(spec);
        bool directory = Directory.Exists(full);
        if (Enabled)
        {
            lock (_gate)
            {
                var input = new SourceInput(table, full, selector, directory);
                if (!_inputs.Contains(input))
                {
                    _inputs.Add(input);
                }
            }
        }
        var files = FileUtil.GetFileOrDirectory(baseDir, spec);
        if (!Enabled)
        {
            return files;
        }

        if (directory)
        {
            files = files.Where(f => !Overlay.TryGetValue(FullPath(f), out var value) || value != null).ToList();
            foreach (var pair in Overlay.Where(p => p.Value != null && Under(p.Key, full)))
            {
                if (!files.Any(f => PathComparer.Equals(FullPath(f), pair.Key)))
                {
                    files.Add(FileUtil.Standardize(pair.Key));
                }
            }

            files.Sort(StringComparer.Ordinal);
        }
        return files;
    }

    public SourceFileContent Find(string file)
    {
        lock (_gate)
        {
            return _files.GetValueOrDefault(FullPath(file));
        }
    }

    public void Guard()
    {
        foreach (var file in Files)
        {
            if (!System.IO.File.Exists(file.File) || Hash(System.IO.File.ReadAllBytes(file.File)) != file.Hash)
            {
                throw RecordEditor.Error("source_conflict", $"Source changed since loading: {file.File}", file.File);
            }
        }
    }

    public static bool Under(string file, string directory)
    {
        var relative = Path.GetRelativePath(directory, file);
        return !Path.IsPathRooted(relative)
            && relative != ".."
            && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }
}
