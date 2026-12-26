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

using Luban.Datas;
using Luban.Defs;
using Luban.Diagnostics;
using Luban.Types;
using Luban.Utils;
using Luban.Validator;

namespace Luban.DataValidator.Builtin.Path;

[Validator("path")]
public class PathValidator : DataValidatorBase
{
    private static readonly NLog.Logger s_logger = NLog.LogManager.GetCurrentClassLogger();

    private readonly string _rootDir;

    private string _rawPattern;

    private IPathPattern _pathPattern;

    public PathValidator(EnvManager options, ValidationSession validation)
    {
        if (
            !options.TryGetOption(
                BuiltinOptionNames.PathValidatorFamily,
                BuiltinOptionNames.PathValidatorRootDir,
                false,
                out _rootDir
            )
        )
        {
            string key = $"{BuiltinOptionNames.PathValidatorFamily}.{BuiltinOptionNames.PathValidatorRootDir}";
            if (validation.FirstWarning(key))
            {
                s_logger.Warn(validation.Messages.Format("warn.validator.path.disabled", key));
            }
        }
    }

    public override void Compile(DefField field, TType type)
    {
        this._rawPattern = DefUtil.TrimBracePairs(Args);

        if (type is not TString)
        {
            ThrowCompileError(field, "只支持string类型");
        }

        string[] ss = _rawPattern.Split(';');
        if (ss.Length < 1)
        {
            ThrowCompileError(field, "");
        }

        string patType = ss[0];
        bool emptyAble = false;
        if (patType.EndsWith('?'))
        {
            patType = patType[0..^1];
            emptyAble = true;
        }

        switch (patType)
        {
            case "normal":
            {
                if (ss.Length != 2)
                {
                    ThrowCompileError(field, "");
                }
                string pat = ss[1];
                int indexOfStar = pat.IndexOf('*');
                if (indexOfStar < 0)
                {
                    ThrowCompileError(field, "必须包含 * ");
                }
                _pathPattern = new SimpleReplacePattern(pat.Substring(0, indexOfStar), pat.Substring(indexOfStar + 1));
                break;
            }
            case "unity":
            {
                if (ss.Length != 1)
                {
                    ThrowCompileError(field, "");
                }
                _pathPattern = new UnityAddressablePattern();
                break;
            }
            case "ue":
            {
                if (ss.Length != 1)
                {
                    ThrowCompileError(field, "");
                }
                _pathPattern = new Ue4ResourcePattern();
                break;
            }
            case "godot":
            {
                if (ss.Length != 1)
                {
                    ThrowCompileError(field, "");
                }
                _pathPattern = new GodotResourcePattern();
                break;
            }
            default:
            {
                ThrowCompileError(field, $"不支持的path模式类型:{patType}");
                break;
            }
        }

        _pathPattern.EmptyAble = emptyAble;
    }

    public override void Validate(DataValidatorContext ctx, TType type, DType data)
    {
        if (string.IsNullOrEmpty(_rootDir))
        {
            return;
        }

        string value = ((DString)data).Value;
        if (value == "" && _pathPattern.EmptyAble)
        {
            return;
        }

        if (!_pathPattern.ExistPath(_rootDir, value))
        {
            Fail(
                ctx,
                data,
                "error.validator.path.not_found",
                new { root = _rootDir, pattern = Args },
                ctx.RecordPath,
                value,
                ctx.Source
            );
        }
    }

    private void ThrowCompileError(DefField def, string err)
    {
        throw new System.ArgumentException($"field:{def} {_rawPattern} 定义不合法. {err}");
    }
}
