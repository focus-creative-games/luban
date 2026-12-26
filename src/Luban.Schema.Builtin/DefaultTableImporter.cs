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

using System.Text.RegularExpressions;
using Luban.Defs;
using Luban.RawDefs;
using Luban.Schema;
using Luban.Utils;

namespace Luban.Schema.Builtin;

[TableImporter("default")]
public class DefaultTableImporter : ITableImporter
{
    private readonly EnvManager _options;
    private readonly LubanConfig _config;

    public DefaultTableImporter(EnvManager options, LubanConfig config)
    {
        _options = options;
        _config = config;
    }

    private static readonly NLog.Logger s_logger = NLog.LogManager.GetCurrentClassLogger();

    public List<RawTable> LoadImportTables()
    {
        string dataDir = _config.InputDataDir;

        string fileNamePatternStr = _options.GetOptionOrDefault(
            "tableImporter",
            "filePattern",
            false,
            "#([a-zA-Z0-9-._]+)(-.*)?$"
        );
        string tableNamespaceFormatStr = _options.GetOptionOrDefault(
            "tableImporter",
            "tableNamespaceFormat",
            false,
            "{0}"
        );
        string tableNameFormatStr = _options.GetOptionOrDefault("tableImporter", "tableNameFormat", false, "Tb{0}");
        string valueTypeNameFormatStr = _options.GetOptionOrDefault(
            "tableImporter",
            "valueTypeNameFormat",
            false,
            "{0}"
        );
        var fileNamePattern = new Regex(fileNamePatternStr);
        var excelExts = new HashSet<string> { "xlsx", "xls", "xlsm", "csv", "tsv" };

        var tables = new List<RawTable>();
        foreach (string file in Directory.GetFiles(dataDir, "*", SearchOption.AllDirectories))
        {
            if (FileUtil.IsIgnoreFile(dataDir, file))
            {
                continue;
            }
            string fileName = Path.GetFileName(file);
            string ext = Path.GetExtension(fileName).TrimStart('.');
            if (!excelExts.Contains(ext))
            {
                continue;
            }
            string fileNameWithoutExt = Path.GetFileNameWithoutExtension(fileName);
            var match = fileNamePattern.Match(fileNameWithoutExt);
            if (!match.Success || match.Groups.Count <= 1)
            {
                continue;
            }

            string relativePath = file.Substring(dataDir.Length + 1).TrimStart('\\').TrimStart('/');
            string namespaceFromRelativePath = Path.GetDirectoryName(relativePath).Replace('/', '.').Replace('\\', '.');

            string rawTableFullName = match.Groups[1].Value;
            string rawTableNamespace = TypeUtil.GetNamespace(rawTableFullName);
            string rawTableName = TypeUtil.GetName(rawTableFullName);
            string tableNamespace = TypeUtil.MakeFullName(
                namespaceFromRelativePath,
                string.Format(tableNamespaceFormatStr, rawTableNamespace)
            );
            string tableName = string.Format(tableNameFormatStr, rawTableName);
            string valueTypeFullName = TypeUtil.MakeFullName(
                tableNamespace,
                string.Format(valueTypeNameFormatStr, rawTableName)
            );
            string comment = match.Groups.Count >= 3 ? match.Groups[2].Value : null;
            comment = comment != null && comment.Length >= 1 ? comment.TrimStart('-').Trim() : "";
            var table = new RawTable()
            {
                Source = SchemaSource.Create(file),
                Namespace = tableNamespace,
                Name = tableName,
                Index = "",
                ValueType = valueTypeFullName,
                ReadSchemaFromFile = true,
                Mode = TableMode.MAP,
                Comment = comment,
                Groups = new List<string> { },
                InputFiles = new List<string> { relativePath },
                OutputFile = "",
                Tags = new Dictionary<string, string>(),
                Variants = new List<string>(),
            };
            s_logger.Debug("import table file:{@}", table);
            tables.Add(table);
        }

        return tables;
    }
}
