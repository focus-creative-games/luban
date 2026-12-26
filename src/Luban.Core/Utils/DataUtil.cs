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

using System.Text;
using Luban.Datas;
using Luban.Defs;
using Luban.Diagnostics;
using Luban.Types;

namespace Luban.Utils;

public static class DataUtil
{
    public static bool ParseBool(string s)
    {
        s = s.ToLower().Trim();
        switch (s)
        {
            case "true":
            case "1":
                return true;
            case "false":
            case "0":
                return false;
            default:
                throw new LubanException("error.data.invalid_bool", s);
        }
    }

    private static readonly string[] dateTimeFormats = new string[]
    {
        "yyyy-M-d HH:mm:ss",
        "yyyy-M-d HH:mm",
        "yyyy-M-d HH",
        "yyyy-M-d",
        //"yyyy/MM/dd HH:mm:ss", "yyyy/MM/dd HH:mm", "yyyy/MM/dd HH", "yyyy/MM/dd",
    };

    public static DDateTime CreateDateTime(string x, TimeZoneInfo timeZone = null)
    {
        DateTime dateTime = DateTime.ParseExact(
            x,
            dateTimeFormats,
            System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None
        );
        //return new DDateTime(TimeZoneInfo.ConvertTime(dateTime, TimeZoneUtil.DefaultTimeZone, TimeZoneInfo.Utc));
        return new DDateTime(dateTime, timeZone);
    }

    public static string FormatDateTime(DateTime datetime)
    {
        return datetime.ToString("yyyy-M-d HH:mm:ss");
    }

    public static byte[] StreamToBytes(Stream stream)
    {
        byte[] bytes = new byte[stream.Length];
        stream.Seek(0, SeekOrigin.Begin);
        stream.ReadExactly(bytes);
        return bytes;
    }

    public static string RemoveStringQuote(string s)
    {
        if (s.Length == 0)
        {
            return s;
        }
        if (s[0] == '\'')
        {
            if (s.Length == 1 || s[s.Length - 1] != '\'')
            {
                throw new LubanException("error.data.bad_string", s);
            }
            return s.Substring(1, s.Length - 2);
        }
        else if (s[0] == '\"')
        {
            if (s.Length == 1 || s[s.Length - 1] != '\"')
            {
                throw new LubanException("error.data.bad_string", s);
            }
            return s.Substring(1, s.Length - 2);
        }
        return s;
    }

    public static string UnEscapeRawString(string s)
    {
        switch (s)
        {
            case "null":
                return null;
            case "\"\"":
                return string.Empty;
            default:
                return s;
        }
    }

    public static string EscapeString(string s)
    {
        return s.Replace("\\", "\\\\").Replace("\"", "\\\"");
    }

    public static string UnEscapeString(string s)
    {
        return s.Replace("\\\"", "\"").Replace("\\\"", "\"");
    }

    public static string EscapeLuaStringWithQuote(string s)
    {
        if (!s.Contains('\"') && !s.Contains('\\') && !s.Contains('\n'))
        {
            return "\"" + s + "\"";
        }

        var multiEqaulChars = new StringBuilder();
        var result = new StringBuilder();
        var startIndex = s.EndsWith(']') ? 1 : 0;
        for (int i = startIndex; i < 100; i++)
        {
            if (i > 0)
            {
                multiEqaulChars.Append('=');
            }
            var multiEqualStr = multiEqaulChars.ToString();
            if (i == 0 || s.Contains(multiEqualStr))
            {
                if (s.Contains("[" + multiEqualStr + "[") || s.Contains("]" + multiEqualStr + "]"))
                {
                    continue;
                }
            }
            result.Clear();
            result.Append('[').Append(multiEqualStr).Append('[');
            result.Append(s);
            result.Append(']').Append(multiEqualStr).Append(']');
            return result.ToString();
        }
        throw new LubanException("error.data.too_complex_string", s);
    }

    //public static string EscapeStringWithQuote(string s)
    //{
    //    return "\"" + s.Replace("\\", "\\\\") + "\"";
    //}

    public static bool IsIgnoreTag(string tagName)
    {
        return tagName == "##";
    }

    public static List<string> ParseTags(string rawTagStr)
    {
        if (string.IsNullOrWhiteSpace(rawTagStr))
        {
            return null;
        }
        var tags = new List<string>(
            rawTagStr.Split(',').Select(t => t.Trim().ToLower()).Where(t => !string.IsNullOrEmpty(t))
        );
        return tags.Count > 0 ? tags : null;
    }

    //public const string SimpleContainerSep = ",;|";

    public static string GetBeanSep(TBean type)
    {
        if (type.Tags != null && type.Tags.TryGetValue("sep", out var s) && !string.IsNullOrWhiteSpace(s))
        {
            return s;
        }
        return ((DefBean)type.DefBean).Sep;
    }

    public static bool IsCollectionEqual(List<DType> a, List<DType> b)
    {
        if (a.Count == b.Count)
        {
            for (int i = 0, n = a.Count; i < n; i++)
            {
                if (!object.Equals(a[i], b[i]))
                {
                    return false;
                }
            }
            return true;
        }
        return false;
    }

    public static string GetImplTypeName(DBean bean)
    {
        return GetImplTypeName(bean.ImplType, bean.Type);
    }

    public static string GetImplTypeName(DefBean implType, DefBean baseType)
    {
        if (implType.Namespace == baseType.Namespace)
        {
            return implType.Name;
        }
        else
        {
            return implType.FullName;
        }
    }

    public static DefBean GetImplTypeByNameOrAlias(DefBean bean, string subType)
    {
        if (string.IsNullOrEmpty(subType))
        {
            throw new LubanException("error.data.polymorphic_type_empty", bean.Namespace);
        }
        DefBean defType = bean.GetHierarchyChildren()
            .FirstOrDefault(c => c.Alias == subType || c.Name == subType || c.FullName == subType);
        if (defType == null)
        {
            throw new LubanException("error.data.polymorphic_type_invalid", bean.Namespace, subType);
        }
        if (defType.IsAbstractType)
        {
            throw new LubanException("error.data.polymorphic_type_abstract", bean.Namespace, subType);
        }
        return defType;
    }

    private const string TAG_UNCHECKED = "unchecked";

    public static bool IsUnchecked(Record rec)
    {
        return rec.Tags != null && rec.Tags.Count > 0 && rec.Tags.Contains(TAG_UNCHECKED);
    }
}
