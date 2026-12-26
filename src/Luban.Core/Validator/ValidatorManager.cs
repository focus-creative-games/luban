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
using Luban.Pipeline;
using Luban.Types;

namespace Luban.Validator;

public class ValidatorManager
{
    private readonly CustomBehaviourManager _behaviours;

    public ValidatorManager(CustomBehaviourManager behaviours, EnvManager env, Diagnostics.ValidationSession validation)
    {
        _behaviours = behaviours;
        _env = env;
        _validation = validation;
    }

    private readonly EnvManager _env;
    private readonly Diagnostics.ValidationSession _validation;

    internal Diagnostics.MessageCatalog Messages => _validation.Messages;

    public void Init() { }

    public void InitValidatorsRecursive(TType type)
    {
        foreach (var (tagName, tagValue) in type.Tags)
        {
            if (TryCreateDataValidator(tagName, tagValue, out var validator))
            {
                type.Validators.Add(validator);
            }
        }
        if (type is TArray array)
        {
            InitValidatorsRecursive(array.ElementType);
        }
        else if (type is TList list)
        {
            InitValidatorsRecursive(list.ElementType);
        }
        else if (type is TSet set)
        {
            InitValidatorsRecursive(set.ElementType);
        }
        else if (type is TMap map)
        {
            InitValidatorsRecursive(map.KeyType);
            InitValidatorsRecursive(map.ValueType);
        }
    }

    public void CompileValidatorsRecursive(TType type, DefField field)
    {
        foreach (var validator in type.Validators)
        {
            validator.Compile(field, type);
        }
        if (type is TArray array)
        {
            CompileValidatorsRecursive(array.ElementType, field);
        }
        else if (type is TList list)
        {
            CompileValidatorsRecursive(list.ElementType, field);
        }
        else if (type is TSet set)
        {
            CompileValidatorsRecursive(set.ElementType, field);
        }
        else if (type is TMap map)
        {
            CompileValidatorsRecursive(map.KeyType, field);
            CompileValidatorsRecursive(map.ValueType, field);
        }
    }

    public IDataValidator CreateDataValidator(string name, string args)
    {
        var validator = _behaviours.CreateBehaviour<IDataValidator, ValidatorAttribute>(name, _env, _validation);
        validator.Args = args;
        return validator;
    }

    public bool TryCreateDataValidator(string name, string args, out IDataValidator validator)
    {
        if (_behaviours.TryCreateBehaviour<IDataValidator, ValidatorAttribute>(name, out validator, _env, _validation))
        {
            validator.Args = args;
            return true;
        }
        return false;
    }
}
