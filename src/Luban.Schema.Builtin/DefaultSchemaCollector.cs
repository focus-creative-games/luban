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

using Luban.Diagnostics;
using Luban.RawDefs;
using Luban.Utils;

namespace Luban.Schema.Builtin;

[SchemaCollector("default")]
public class DefaultSchemaCollector : SchemaCollectorBase
{
    private readonly SchemaManager _schema;
    private readonly EnvManager _options;

    public DefaultSchemaCollector(SchemaManager schema, EnvManager options)
        : base(schema.Messages)
    {
        _schema = schema;
        _options = options;
    }

    private static readonly NLog.Logger s_logger = NLog.LogManager.GetCurrentClassLogger();

    private LubanConfig _config;

    public override void Load(LubanConfig config)
    {
        _config = config;

        foreach (var importFile in _config.Imports)
        {
            s_logger.Debug("import schema file:{} type:{}", importFile.FileName, importFile.Type);
            string ext = FileUtil.GetExtensionWithoutDot(importFile.FileName);
            if (string.IsNullOrEmpty(ext))
            {
                throw new LubanException("error.schema.file_no_extension", importFile.FileName);
            }
            var schemaLoader = _schema.CreateSchemaLoader(ext, importFile.Type, this);
            schemaLoader.Load(importFile.FileName);
        }

        LoadTablesFromTableImporter();
        ResolveTableVariants();
        LoadTableValueTypeSchemasFromFile();
    }

    public override RawAssembly CreateRawAssembly()
    {
        return CreateRawAssembly(_config);
    }

    private void LoadTableValueTypeSchemasFromFile()
    {
        var tasks = new List<Task>();
        string beanSchemaLoaderName = _options.GetOptionOrDefault(
            BuiltinOptionNames.SchemaCollectorFamily,
            "beanSchemaLoader",
            true,
            "default"
        );
        foreach (var table in Tables.Where(t => t.ReadSchemaFromFile))
        {
            tasks.Add(
                Task.Run(() =>
                {
                    var (file, sheet) = FileUtil.SplitFileAndSheetName(FileUtil.Standardize(table.InputFiles[0]));
                    string path = FileUtil.Combine(_config.InputDataDir, file);
                    // Keep the sheet prefix outside the path, even when the data directory contains '@'.
                    string fullPath = sheet == null ? path : $"{sheet}@{path}";
                    IBeanSchemaLoader schemaLoader = _schema.CreateBeanSchemaLoader(beanSchemaLoaderName);
                    RawBean bean = schemaLoader.Load(fullPath, table.ValueType, table);
                    bean.Groups = new List<string>(table.Groups);
                    Add(bean);
                })
            );
        }
        Task.WaitAll(tasks.ToArray());
    }

    private void LoadTablesFromTableImporter()
    {
        string tableImporterName = _options.GetOptionOrDefault("tableImporter", "name", false, "default");
        if (string.IsNullOrWhiteSpace(tableImporterName) || tableImporterName == "none")
        {
            return;
        }
        ITableImporter tableImporter = _schema.CreateTableImporter(tableImporterName, _config);
        foreach (var table in tableImporter.LoadImportTables())
        {
            Add(table);
        }
    }
}
