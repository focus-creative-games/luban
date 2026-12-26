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

using System.Globalization;
using System.Text.Json;
using NLog;

namespace Luban.Diagnostics;

public sealed class MessageCatalog
{
    private static readonly Logger s_logger = LogManager.GetCurrentClassLogger();

    private static readonly Dictionary<string, string> s_en = LoadResource("en");
    private static readonly Dictionary<string, string> s_zh = LoadResource("zh");
    public static MessageCatalog English { get; } = new("en");

    private readonly Dictionary<string, string> _messages;
    public string Locale { get; }

    static MessageCatalog()
    {
        ValidateKeyParity();
    }

    public MessageCatalog(string locale)
    {
        Locale = ResolveLocale(locale, out string unknown);
        _messages = Locale == "zh" ? s_zh : s_en;
        if (unknown != null)
        {
            s_logger.Warn(Format("warn.cli.unknown_locale", unknown, Locale));
        }
    }

    public string Format(string key, params object[] args)
    {
        if (!_messages.TryGetValue(key, out var template))
        {
            if (args == null || args.Length == 0)
            {
                return key;
            }
            return $"{key}: {string.Join(", ", args)}";
        }

        if (args == null || args.Length == 0)
        {
            return template;
        }

        try
        {
            return string.Format(CultureInfo.InvariantCulture, template, args);
        }
        catch (FormatException)
        {
            return $"{key}: {string.Join(", ", args)}";
        }
    }

    private static string ResolveLocale(string locale, out string unknownLocale)
    {
        unknownLocale = null;
        if (string.IsNullOrWhiteSpace(locale))
        {
            string ui = CultureInfo.CurrentUICulture.Name;
            return ui.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ? "zh" : "en";
        }

        string normalized = locale.Trim().ToLowerInvariant();
        if (normalized == "zh" || normalized.StartsWith("zh-"))
        {
            return "zh";
        }
        if (normalized == "en" || normalized.StartsWith("en-"))
        {
            return "en";
        }

        unknownLocale = locale;
        return "en";
    }

    private static Dictionary<string, string> LoadResource(string locale)
    {
        var assembly = typeof(MessageCatalog).Assembly;
        string resourceName = $"Luban.Resources.messages_{locale}.json";
        using var stream = assembly.GetManifestResourceStream(resourceName);
        if (stream == null)
        {
            throw new InvalidOperationException($"missing embedded resource: {resourceName}");
        }

        using var reader = new StreamReader(stream);
        string json = reader.ReadToEnd();
        var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
        return dict != null
            ? new Dictionary<string, string>(dict, StringComparer.Ordinal)
            : new Dictionary<string, string>(StringComparer.Ordinal);
    }

    private static void ValidateKeyParity()
    {
        foreach (var key in s_en.Keys.Except(s_zh.Keys))
        {
            s_logger.Warn("message key '{0}' exists in en but missing in zh", key);
        }
        foreach (var key in s_zh.Keys.Except(s_en.Keys))
        {
            s_logger.Warn("message key '{0}' exists in zh but missing in en", key);
        }
    }
}
