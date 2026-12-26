namespace Luban.Inspection;

/// <summary>Stage every file before replacing any destination; rollback ordinary I/O failures.</summary>
internal static class TextFileCommit
{
    public static void Save(TextSourceFiles sources, IReadOnlyDictionary<string, byte[]> replacements)
    {
        var staged = new Dictionary<string, (string Temp, string Backup)>(TextSourceFiles.PathComparer);
        var committed = new List<string>();
        bool preserveBackups = false;
        try
        {
            foreach (var pair in replacements.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                RecordEditor.RegularPath(pair.Key);
                var prefix = Path.Combine(
                    Path.GetDirectoryName(pair.Key),
                    ".luban-edit-" + Guid.NewGuid().ToString("N")
                );
                var temp = prefix + ".tmp";
                staged[pair.Key] = (temp, prefix + ".bak");
                if (pair.Value == null)
                {
                    continue;
                }

                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    stream.Write(pair.Value);
                    stream.Flush(flushToDisk: true);
                }
                if (!OperatingSystem.IsWindows() && File.Exists(pair.Key))
                {
                    File.SetUnixFileMode(temp, File.GetUnixFileMode(pair.Key));
                }
            }
            sources.Guard();
            foreach (var file in staged.Keys)
            {
                var old = sources.Find(file);
                if (
                    old != null && (!File.Exists(file) || TextSourceFiles.Hash(File.ReadAllBytes(file)) != old.Hash)
                    || old == null && File.Exists(file)
                )
                {
                    throw RecordEditor.Error("source_conflict", "Source changed before commit", file);
                }

                var stage = staged[file];
                if (replacements[file] == null)
                {
                    File.Move(file, stage.Backup);
                }
                else if (old != null)
                {
                    File.Replace(stage.Temp, file, stage.Backup);
                }
                else
                {
                    File.Move(stage.Temp, file);
                }

                committed.Add(file);
                if (old != null && TextSourceFiles.Hash(File.ReadAllBytes(stage.Backup)) != old.Hash)
                {
                    throw RecordEditor.Error("source_conflict", "Source was replaced concurrently during commit", file);
                }
            }
            foreach (var source in sources.Files)
            {
                var expected = replacements.TryGetValue(source.File, out var bytes)
                    ? bytes == null
                        ? null
                        : TextSourceFiles.Hash(bytes)
                    : source.Hash;
                if (
                    expected == null
                        ? File.Exists(source.File)
                        : !File.Exists(source.File) || TextSourceFiles.Hash(File.ReadAllBytes(source.File)) != expected
                )
                {
                    throw RecordEditor.Error("source_conflict", "An input changed during commit", source.File);
                }
            }
            foreach (var pair in replacements.Where(p => sources.Find(p.Key) == null))
            {
                if (
                    pair.Value != null
                    && (
                        !File.Exists(pair.Key)
                        || TextSourceFiles.Hash(File.ReadAllBytes(pair.Key)) != TextSourceFiles.Hash(pair.Value)
                    )
                )
                {
                    throw RecordEditor.Error(
                        "source_conflict",
                        "A newly created input changed during commit",
                        pair.Key
                    );
                }
            }
        }
        catch (Exception failure)
        {
            var recovery = new List<string>();
            foreach (var file in committed.AsEnumerable().Reverse())
            {
                try
                {
                    var candidate = replacements[file];
                    if (
                        candidate == null
                            ? File.Exists(file)
                            : !File.Exists(file)
                                || TextSourceFiles.Hash(File.ReadAllBytes(file)) != TextSourceFiles.Hash(candidate)
                    )
                    {
                        throw new IOException("Destination changed again; preserving recovery backup");
                    }

                    var backup = staged[file].Backup;
                    if (File.Exists(backup))
                    {
                        File.Move(backup, file, overwrite: true);
                    }
                    else
                    {
                        File.Delete(file);
                    }
                }
                catch
                {
                    recovery.Add(staged[file].Backup);
                }
            }
            preserveBackups = recovery.Count > 0;
            if (preserveBackups)
            {
                throw RecordEditor.Error(
                    "rollback_incomplete",
                    "Commit failed and concurrent changes prevented complete rollback",
                    details: new { backups = recovery, cause = failure.Message }
                );
            }

            if (failure is Luban.Diagnostics.LubanException)
            {
                throw;
            }

            throw RecordEditor.Error(
                "commit_failed",
                "Source commit failed; written destinations were rolled back",
                details: new { rolledBack = true, cause = failure.Message }
            );
        }
        finally
        {
            foreach (var stage in staged.Values)
            {
                TryDelete(stage.Temp);
                if (!preserveBackups)
                {
                    TryDelete(stage.Backup);
                }
            }
        }
    }

    private static void TryDelete(string file)
    {
        try
        {
            if (File.Exists(file))
            {
                File.Delete(file);
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
