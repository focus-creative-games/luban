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

using Luban.RawDefs;

namespace Luban.Schema;

public class LubanConfig
{
    internal LubanConfig Fork()
    {
        var copy = (LubanConfig)MemberwiseClone();
        copy.Groups = Groups
            ?.Select(group => new RawGroup { IsDefault = group.IsDefault, Names = group.Names?.ToList() })
            .ToList();
        copy.Targets = Targets
            ?.Select(target => new RawTarget
            {
                Name = target.Name,
                Manager = target.Manager,
                TopModule = target.TopModule,
                Groups = target.Groups?.ToList(),
            })
            .ToList();
        copy.Imports = Imports
            ?.Select(file => new SchemaFileInfo { FileName = file.FileName, Type = file.Type })
            .ToList();
        copy.Xargs = Xargs?.ToList();
        copy.Profiles = Profiles?.ToDictionary(pair => pair.Key, pair => pair.Value?.Fork(), Profiles.Comparer);
        return copy;
    }

    public string ConfigFileName { get; set; }

    /// <summary>Directory containing luban.conf; used to relativize schema source paths.</summary>
    public string ConfigDir { get; set; }

    public List<RawGroup> Groups { get; set; }

    public List<RawTarget> Targets { get; set; }

    public List<SchemaFileInfo> Imports { get; set; }

    public List<string> Xargs { get; set; }
    public Dictionary<string, RunProfile> Profiles { get; set; } = new(StringComparer.Ordinal);

    public string InputDataDir { get; set; }
}
