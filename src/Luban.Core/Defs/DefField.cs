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
using Luban.Types;
using Luban.Utils;
using Luban.Validator;

namespace Luban.Defs;

public class DefField
{
    private static readonly NLog.Logger s_logger = NLog.LogManager.GetCurrentClassLogger();

    public DefAssembly Assembly => HostType.Assembly;

    public DefBean HostType { get; }

    public string Name { get; }

    public string Alias { get; }

    public string Type { get; }

    public TType CType { get; private set; }

    public bool IsNullable => CType.IsNullable;

    public string Comment { get; }

    public int AutoId { get; set; }

    // public string EscapeComment => DefUtil.EscapeCommentByCurrentLanguage(Comment);

    public Dictionary<string, string> Tags { get; }

    public List<string> Variants { get; }

    public string CurrentVariantNameWithoutFieldName { get; private set; }

    public string CurrentVariantNameWithFieldName { get; private set; }

    public string CurrentVariantNameWithFieldNameOrOrigin => CurrentVariantNameWithFieldName ?? Name;

    public bool IgnoreNameValidation { get; set; }

    public bool HasTag(string attrName)
    {
        return Tags != null && Tags.ContainsKey(attrName);
    }

    public string GetTag(string attrName)
    {
        return Tags != null && Tags.TryGetValue(attrName, out var value) ? value : null;
    }

    public List<string> Groups { get; }

    public RawField RawField { get; }

    public DefField(DefBean host, RawField f, int idOffset)
    {
        HostType = host;
        Name = f.Name;
        Alias = f.Alias;
        Type = f.Type;
        Comment = f.Comment;
        Tags = f.Tags;
        Variants = f.Variants;
        IgnoreNameValidation = f.NotNameValidation;
        this.Groups = f.Groups;
        this.RawField = f;
    }

    public override string ToString()
    {
        return $"{HostType.FullName}.{Name}";
    }

    public void Compile()
    {
        if (Variants != null && Variants.Count > 0)
        {
            string variantKey = $"{HostType.FullName}.{Name}";
            if (HostType.Assembly.TryGetVariantNameOrDefault(variantKey, out var variantName))
            {
                if (!Variants.Contains(variantName))
                {
                    throw new LubanException(
                        HostType.Source,
                        "error.def.field.variant_not_in_list",
                        HostType.FullName,
                        Name,
                        variantKey,
                        variantName,
                        string.Join(",", Variants)
                    );
                }
                CurrentVariantNameWithoutFieldName = variantName;
                CurrentVariantNameWithFieldName = $"{Name}@{variantName}";
            }
            else
            {
                s_logger.Warn(
                    Assembly.Validators.Messages.Format(
                        "warn.def.field.variant_not_set",
                        HostType.FullName,
                        Name,
                        variantKey
                    )
                );
            }
        }
        try
        {
            CType = Assembly.CreateType(HostType.Namespace, Type, false);
        }
        catch (Exception e)
        {
            throw new LubanException(e, HostType.Source, "error.def.field.invalid_type", HostType.FullName, Name, Type);
        }

        //if (IsNullable && (CType.IsCollection || (CType is TBean)))
        //{
        //    throw new Exception($"type:{HostType.FullName} field:{Name} type:{Type} is collection or bean. not support nullable");
        //}

        switch (CType)
        {
            case TArray t:
            {
                if (t.ElementType is TBean e && !e.IsDynamic && e.DefBean.HierarchyFields.Count == 0)
                {
                    throw new LubanException(e.DefBean.Source, "error.def.container.empty_bean", e.DefBean.FullName);
                }
                break;
            }
            case TList t:
            {
                if (t.ElementType is TBean e && !e.IsDynamic && e.DefBean.HierarchyFields.Count == 0)
                {
                    throw new LubanException(e.DefBean.Source, "error.def.container.empty_bean", e.DefBean.FullName);
                }
                break;
            }
        }

        Assembly.Validators.InitValidatorsRecursive(CType);
    }

    public void PostCompile()
    {
        CType.PostCompile(this);
        Assembly.Validators.CompileValidatorsRecursive(CType, this);
    }

    public static void CompileFields<T>(DefTypeBase hostType, List<T> fields)
        where T : DefField
    {
        var names = new HashSet<string>();
        int nextAutoId = 1;
        foreach (var f in fields)
        {
            var name = f.Name;
            if (name.Length == 0)
            {
                throw new LubanException(hostType.Source, "error.def.field.empty_name", hostType.FullName);
            }
            if (!names.Add(name))
            {
                throw new LubanException(hostType.Source, "error.def.field.duplicate", hostType.FullName, name);
            }
            if (TypeUtil.ToCsStyleName(name) == hostType.Name)
            {
                throw new LubanException(
                    hostType.Source,
                    "error.def.field.csharp_name_conflict",
                    hostType.FullName,
                    name
                );
            }
            f.AutoId = nextAutoId++;
        }

        var aliasNames = new Dictionary<string, DefField>();
        foreach (var f in fields)
        {
            if (!string.IsNullOrEmpty(f.Alias))
            {
                if (!aliasNames.TryAdd(f.Alias, f))
                {
                    throw new LubanException(
                        hostType.Source,
                        "error.def.field.alias_duplicate_field",
                        hostType.FullName,
                        f.Name,
                        f.Alias,
                        aliasNames[f.Alias].Name
                    );
                }
                if (names.Contains(f.Alias))
                {
                    throw new LubanException(
                        hostType.Source,
                        "error.def.field.alias_duplicate_name",
                        hostType.FullName,
                        f.Name,
                        f.Alias
                    );
                }
            }
            f.Compile();
        }
    }
}
