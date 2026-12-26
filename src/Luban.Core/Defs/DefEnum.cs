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

namespace Luban.Defs;

public class DefEnum : DefTypeBase
{
    public class Item
    {
        public string Name { get; set; }

        public string Value { get; set; }

        public string Alias { get; set; }

        public string AliasOrName => string.IsNullOrWhiteSpace(Alias) ? Name : Alias;

        public int IntValue { get; set; }

        public string Comment { get; set; }

        public string CommentOrAlias => string.IsNullOrEmpty(Comment) ? Alias : Comment;

        public Dictionary<string, string> Tags { get; set; }

        public bool HasTag(string attrName)
        {
            return Tags != null && Tags.ContainsKey(attrName);
        }

        public string GetTag(string attrName)
        {
            return Tags != null && Tags.TryGetValue(attrName, out var value) ? value : null;
        }
    }

    public bool IsFlags { get; }

    public bool IsUniqueItemId { get; }

    public List<Item> Items { get; } = new();

    private readonly Dictionary<string, int> _nameOrAlias2Value = new();

    private readonly Dictionary<int, string> _vaule2Name = new();

    public bool HasZeroValueItem => this.Items.Any(item => item.IntValue == 0);

    public bool TryValueByNameOrAlias(string name, out int value)
    {
        return _nameOrAlias2Value.TryGetValue(name, out value);
    }

    public int GetValueByNameOrAlias(string name, char sep = '|')
    {
        // TODO flags ?
        if (!name.Contains(sep))
        {
            return GetBasicValueByNameOrAlias(name);
        }
        int combindValue = 0;
        foreach (var s in name.Split(sep))
        {
            combindValue |= GetBasicValueByNameOrAlias(s.Trim());
        }
        return combindValue;
    }

    private int GetBasicValueByNameOrAlias(string name)
    {
        if (_nameOrAlias2Value.TryGetValue(name, out var value))
        {
            return value;
        }
        else if (int.TryParse(name, out value))
        {
            if (!_vaule2Name.ContainsKey(value) && !IsFlags)
            {
                throw new LubanException(Source, "error.def.enum.invalid_int_value", value, FullName);
            }
            return value;
        }
        else
        {
            throw new LubanException(Source, "error.def.enum.invalid_name", name, FullName);
        }
    }

    public DefEnum(RawEnum e)
    {
        Name = e.Name;
        Namespace = e.Namespace;
        IsFlags = e.IsFlags;
        IsUniqueItemId = e.IsUniqueItemId;
        Comment = e.Comment;
        Tags = e.Tags;
        Groups = e.Groups;
        TypeMappers = e.TypeMappers is { Count: > 0 } ? e.TypeMappers : null;
        Source = e.Source;
        foreach (var item in e.Items)
        {
            Items.Add(
                new Item
                {
                    Name = item.Name,
                    Alias = item.Alias,
                    Value = item.Value,
                    Comment = string.IsNullOrWhiteSpace(item.Comment) ? item.Alias : item.Comment,
                    Tags = item.Tags,
                }
            );
        }
    }

    public override void Compile()
    {
        var fullName = FullName;

        int lastEnumValue = -1;
        var names = new HashSet<string>();
        foreach (var item in Items)
        {
            string value = item.Value.ToLower();
            if (!names.Add(item.Name))
            {
                throw new LubanException(Source, "error.def.enum.duplicate_item", fullName, item.Name);
            }
            if (string.IsNullOrEmpty(value))
            {
                //  A,
                item.IntValue = ++lastEnumValue;
                item.Value = item.IntValue.ToString();
            }
            else if (int.TryParse(item.Value, out var v))
            {
                //  A = 5,
                item.IntValue = v;
                lastEnumValue = v;
            }
            else if (value.StartsWith("0x"))
            {
                if (int.TryParse(value.Substring(2), System.Globalization.NumberStyles.HexNumber, null, out var x))
                {
                    item.IntValue = x;
                    lastEnumValue = x;
                }
                else
                {
                    throw new LubanException(
                        Source,
                        "error.def.enum.invalid_item_value",
                        fullName,
                        item.Name,
                        item.Value
                    );
                }
            }
            else if (IsFlags)
            {
                //  D = A | B | C,
                string[] itemNames = item.Value.Split('|').Select(s => s.Trim()).ToArray();
                foreach (var n in itemNames)
                {
                    var index = Items.FindIndex(i => i.Name == n);
                    if (index < 0)
                    {
                        throw new LubanException(
                            Source,
                            "error.def.enum.invalid_item_value",
                            fullName,
                            item.Name,
                            item.Value
                        );
                    }
                    item.IntValue |= Items[index].IntValue;
                }
            }
            else
            {
                throw new LubanException(Source, "error.def.enum.invalid_item_value", fullName, item.Name, item.Value);
            }

            if (!string.IsNullOrWhiteSpace(item.Name) && !_nameOrAlias2Value.TryAdd(item.Name, item.IntValue))
            {
                throw new LubanException(Source, "error.def.enum.duplicate_name", fullName, Name);
            }

            if (!string.IsNullOrWhiteSpace(item.Alias) && !_nameOrAlias2Value.TryAdd(item.Alias, item.IntValue))
            {
                throw new LubanException(Source, "error.def.enum.duplicate_alias", fullName, Name, item.Alias);
            }
            if (_vaule2Name.TryGetValue(item.IntValue, out var itemName))
            {
                if (IsUniqueItemId)
                {
                    throw new LubanException(
                        Source,
                        "error.def.enum.duplicate_value",
                        fullName,
                        item.IntValue,
                        itemName,
                        item.Name
                    );
                }
            }
            else
            {
                _vaule2Name.Add(item.IntValue, item.Name);
            }
        }
    }
}
