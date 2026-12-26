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

using Luban.DataLoader;
using Luban.Datas;
using Luban.Defs;
using Luban.Diagnostics;
using Luban.RawDefs;
using Luban.Types;
using Luban.Utils;

namespace Luban.L10N;

[TextProvider("default")]
public class DefaultTextProvider : ITextProvider
{
    private readonly GenerationContext _data;
    private readonly EnvManager _options;
    private readonly DataLoaderManager _loaders;

    public DefaultTextProvider(GenerationContext data, EnvManager options, DataLoaderManager loaders)
    {
        _data = data;
        _options = options;
        _loaders = loaders;
    }

    private static readonly NLog.Logger s_logger = NLog.LogManager.GetCurrentClassLogger();

    private string _keyFieldName;
    private string _ValueFieldName;

    private bool _convertTextKeyToValue;

    private readonly Dictionary<string, string> _texts = new();

    private readonly HashSet<string> _unknownTextKeys = new();

    public void Load()
    {
        EnvManager env = _options;

        _keyFieldName = env.GetOptionOrDefault(
            BuiltinOptionNames.L10NFamily,
            BuiltinOptionNames.L10NTextFileKeyFieldName,
            false,
            ""
        );
        if (string.IsNullOrWhiteSpace(_keyFieldName))
        {
            throw new LubanException(
                "error.l10n.missing_key_field",
                BuiltinOptionNames.L10NFamily,
                BuiltinOptionNames.L10NTextFileKeyFieldName
            );
        }

        _convertTextKeyToValue = DataUtil.ParseBool(
            env.GetOptionOrDefault(
                BuiltinOptionNames.L10NFamily,
                BuiltinOptionNames.L10NConvertTextKeyToValue,
                false,
                "false"
            )
        );
        if (_convertTextKeyToValue)
        {
            _ValueFieldName = env.GetOptionOrDefault(
                BuiltinOptionNames.L10NFamily,
                BuiltinOptionNames.L10NTextFileLanguageFieldName,
                false,
                ""
            );
            if (string.IsNullOrWhiteSpace(_ValueFieldName))
            {
                throw new LubanException(
                    "error.l10n.missing_language_field",
                    BuiltinOptionNames.L10NFamily,
                    BuiltinOptionNames.L10NTextFileLanguageFieldName
                );
            }
        }

        string textProviderFile = env.GetOption(
            BuiltinOptionNames.L10NFamily,
            BuiltinOptionNames.L10NTextFilePath,
            false
        );
        LoadTextListFromFile(textProviderFile);
    }

    public bool ConvertTextKeyToValue => _convertTextKeyToValue;

    public bool IsValidKey(string key)
    {
        return _texts.ContainsKey(key);
    }

    public bool TryGetText(string key, out string text)
    {
        return _texts.TryGetValue(key, out text);
    }

    private void LoadTextListFromFile(string fileName)
    {
        var ass = new DefAssembly(
            new RawAssembly()
            {
                Targets = new List<RawTarget>
                {
                    new() { Name = "default", Manager = "Tables" },
                },
            },
            "default",
            new List<string>(),
            null,
            null,
            _data.Assembly.Validators
        );

        var rawFields = new List<RawField>
        {
            new() { Name = _keyFieldName, Type = "string" },
        };
        if (_convertTextKeyToValue)
        {
            rawFields.Add(new() { Name = _ValueFieldName, Type = "string" });
        }
        var defTableRecordType = new DefBean(
            new RawBean()
            {
                Namespace = "__intern__",
                Name = "__TextInfo__",
                Parent = "",
                Alias = "",
                IsValueType = false,
                Sep = "",
                Fields = rawFields,
            }
        )
        {
            Assembly = ass,
        };

        ass.AddType(defTableRecordType);
        defTableRecordType.PreCompile();
        defTableRecordType.Compile();
        defTableRecordType.PostCompile();
        var tableRecordType = TBean.Create(false, defTableRecordType, null);

        string inputDataDir = _data.GetInputDataPath();
        foreach (string subFile in fileName.Split(';', ','))
        {
            foreach (var atomFile in FileUtil.GetFileOrDirectory(inputDataDir, subFile))
            {
                (var actualFile, var sheetName) = FileUtil.SplitFileAndSheetName(FileUtil.Standardize(atomFile));
                var records = _loaders.LoadTableFile(
                    tableRecordType,
                    actualFile,
                    sheetName,
                    new Dictionary<string, string>()
                );

                foreach (var r in records)
                {
                    DBean data = r.Data;

                    string key = ((DString)data.GetField(_keyFieldName)).Value;
                    string value = _convertTextKeyToValue ? ((DString)data.GetField(_ValueFieldName)).Value : key;
                    if (string.IsNullOrEmpty(key))
                    {
                        s_logger.Error(_data.Validation.Messages.Format("error.l10n.empty_key", atomFile, key));
                        ReportInvalidKey(r, key, "error.l10n.empty_key", atomFile);
                        continue;
                    }
                    if (!_texts.TryAdd(key, value))
                    {
                        s_logger.Error(_data.Validation.Messages.Format("error.l10n.duplicate_key", atomFile, key));
                        ReportInvalidKey(r, key, "error.l10n.duplicate_key", atomFile);
                    }
                }
            }
        }
    }

    public void AddUnknownKey(string key)
    {
        _unknownTextKeys.Add(key);
    }

    private void ReportInvalidKey(Record record, string key, string code, string file)
    {
        var source = record.GetSource(_keyFieldName);
        _data.Validation.Add(
            new DiagnosticItem
            {
                Category = "validation",
                Rule = "text",
                Code = code,
                Message = _data.Validation.Messages.Format(code, file, key),
                FieldPath = _keyFieldName,
                ActualValue = key,
                Expected = new { nonEmpty = true, unique = true },
                Source = source,
                File = source.File,
                Location = source.Cell ?? source.Path ?? source.Sheet,
            }
        );
    }

    public void ProcessDatas()
    {
        if (_convertTextKeyToValue)
        {
            var trans = new TextKeyToValueTransformer(this, _data.Validation.Messages);
            foreach (var table in _data.Tables)
            {
                foreach (var record in _data.GetTableAllDataList(table))
                {
                    record.Data = (DBean)record.Data.Apply(trans, table.ValueTType);
                }
            }
        }
    }
}
