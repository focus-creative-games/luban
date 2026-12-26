// Copyright 2025 Code Philosophy
//
// Permission is hereby granted, free of charge, to any person obtaining a copy
// of this software and associated documentation files (the "Software"), to deal
// in the Software without restriction, including without limitation the rights
// to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
// copies of the Software, and to permit persons to whom the Software is
// furnished to do so, subject to the following conditions:
//
// The above copyright notice and this permission notice shall be included in all
// copies or substantial portions of the Software.
//
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
// AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
// SOFTWARE.

using Luban.CustomBehaviour;
using Luban.Defs;
using Luban.Diagnostics;
using Luban.Inspection;
using Luban.Pipeline;
using Luban.Types;
using Luban.Utils;

namespace Luban.DataLoader;

public class DataLoaderManager
{
    private readonly CustomBehaviourManager _behaviours;

    public DataLoaderManager(
        CustomBehaviourManager behaviours,
        ValidationSession validation,
        TextSourceFiles sourceFiles
    )
    {
        _behaviours = behaviours;
        _validation = validation;
        _sourceFiles = sourceFiles;
    }

    private readonly ValidationSession _validation;
    private readonly TextSourceFiles _sourceFiles;

    private static readonly NLog.Logger s_logger = NLog.LogManager.GetCurrentClassLogger();

    public void Init() { }

    public void LoadDatas(GenerationContext ctx)
    {
        var tasks = ctx.Tables.Select(t => Task.Run(() => LoadTable(ctx, t))).ToArray();
        Task.WaitAll(tasks);
        if (tasks.Length == 0)
        {
            _validation.Stage("type", "passed");
            _validation.Stage("index", "passed");
        }
    }

    private void LoadTable(GenerationContext ctx, DefTable table)
    {
        string inputDataDir = ctx.GetInputDataPath();
        var records = new List<Record>();
        try
        {
            // Enumerate every input before starting workers, so discovery errors cannot leave detached loads.
            var inputs = new List<(string File, string SubAsset, Dictionary<string, string> Options)>();
            foreach (var inputFile in table.InputFiles)
            {
                s_logger.Trace("load table:{} file:{}", table.FullName, inputFile);
                var (actualFile, subAssetName) = FileUtil.SplitFileAndSheetName(FileUtil.Standardize(inputFile));
                var options = new Dictionary<string, string>();
                foreach (
                    var atomFile in _sourceFiles.Resolve(
                        table.FullName,
                        inputDataDir,
                        Path.Combine(inputDataDir, actualFile),
                        subAssetName
                    )
                )
                {
                    s_logger.Trace("load table:{} atomfile:{}", table.FullName, atomFile);
                    inputs.Add((atomFile, subAssetName, options));
                }
            }
            var tasks = inputs
                .Select(input => Task.Run(() => LoadTableFile(table, input.File, input.SubAsset, input.Options)))
                .ToArray();
            Task.WaitAll(tasks);
            foreach (var task in tasks)
            {
                records.AddRange(task.Result);
            }
        }
        catch
        {
            _validation.Stage("type", "failed", "table_parse_failed");
            throw;
        }
        _validation.Stage("type", "passed");
        _validation.RecordLoaded(table, records.Count);
        try
        {
            ctx.AddDataTable(table, records, null);
            _validation.RecordFiltered(records.Count - ctx.GetTableAllDataList(table).Count);
            _validation.Stage("index", "passed");
        }
        catch
        {
            _validation.Stage("index", "failed", "table_index_failed");
            throw;
        }
    }

    public List<Record> LoadTableFile(
        DefTable table,
        string file,
        string subAssetName,
        Dictionary<string, string> options
    )
    {
        try
        {
            s_logger.Trace("load table:{} file:{}", table.FullName, file);
            if (
                !File.Exists(file)
                && !Directory.Exists(file)
                && !_sourceFiles.Overlay.ContainsKey(TextSourceFiles.FullPath(file))
            )
            {
                throw new LubanException("error.data.input_not_exist", table.FullName, file);
            }
            string loaderName = options.TryGetValue("loader", out var name)
                ? name
                : FileUtil.GetExtensionWithoutDot(file);
            var loader = CreateDataLoader(loaderName);
            using var stream = _sourceFiles.OpenRead(file);
            loader.Load(file, subAssetName, stream);
            bool multi = IsMultiRecordFile(file, subAssetName);
            var records = multi
                ? loader.ReadMulti(table.ValueTType)
                : new List<Record> { loader.ReadOne(table.ValueTType) };
            for (int i = 0; i < records.Count; i++)
            {
                var record = records[i];
                if (record == null)
                {
                    continue;
                }

                record.Origin = new RecordOrigin
                {
                    File = TextSourceFiles.FullPath(file),
                    Format = loaderName,
                    Selector = subAssetName,
                    Collection = multi,
                    Index = record.SourceRecordIndex ?? i,
                };
            }
            return records.Where(r => r != null).ToList();
        }
        catch (DataCreateException e)
        {
            if (string.IsNullOrEmpty(e.OriginDataLocation))
            {
                e.OriginDataLocation = file;
            }
            throw;
        }
        catch (Exception e)
        {
            throw new LubanException(e, "error.data.load_table_file_fail", file);
        }
    }

    public List<Record> LoadTableFile(
        TBean valueType,
        string file,
        string subAssetName,
        Dictionary<string, string> options
    )
    {
        try
        {
            string loaderName = options.TryGetValue("loader", out var name)
                ? name
                : FileUtil.GetExtensionWithoutDot(file);
            var loader = CreateDataLoader(loaderName);
            using var stream = _sourceFiles.OpenRead(file);
            loader.Load(file, subAssetName, stream);
            if (IsMultiRecordFile(file, subAssetName))
            {
                return loader.ReadMulti(valueType);
            }
            return new List<Record> { loader.ReadOne(valueType) };
        }
        catch (DataCreateException e)
        {
            if (string.IsNullOrEmpty(e.OriginDataLocation))
            {
                e.OriginDataLocation = file;
            }
            throw;
        }
        catch (Exception e)
        {
            throw new LubanException(e, "error.data.load_table_file_fail", file);
        }
    }

    private static bool IsMultiRecordField(string sheet)
    {
        return !string.IsNullOrEmpty(sheet) && sheet.StartsWith("*");
    }

    private static bool IsMultiRecordFile(string file, string sheetOrFieldName)
    {
        return FileUtil.IsExcelFile(file) || IsMultiRecordField(sheetOrFieldName);
    }

    public IDataLoader CreateDataLoader(string loaderName)
    {
        return _behaviours.CreateBehaviour<IDataLoader, DataLoaderAttribute>(loaderName, _validation.Messages);
    }
}
