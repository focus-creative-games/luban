"""Format/check all repository C# sources, including files excluded from the solution.

Run from any directory. Requires the repository's .NET SDK and Python standard library.
"""
import argparse
from pathlib import Path
import subprocess
import tempfile
import xml.etree.ElementTree as ET


ROOT = Path(__file__).resolve().parents[2]


def run(command, **kwargs):
    return subprocess.run(command, cwd=ROOT, check=True, **kwargs)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--check", action="store_true", help="Verify without changing source files")
    args = parser.parse_args()
    output = subprocess.check_output(
        ["git", "-c", "core.fsmonitor=false", "ls-files", "--cached", "--others", "--exclude-standard", "-z", "--", "*.cs"], cwd=ROOT
    )
    files = sorted({path.decode("utf-8") for path in output.split(b"\0") if path and (ROOT / path.decode("utf-8")).is_file()})
    if not files:
        return
    run(["dotnet", "tool", "restore"])
    # A single syntax-analysis project covers auxiliary/runtime sources as well as solution sources.
    # It has no package dependencies and is never used to build the product.
    with tempfile.TemporaryDirectory(prefix="luban-format-") as directory:
        project = ET.Element("Project", Sdk="Microsoft.NET.Sdk")
        properties = ET.SubElement(project, "PropertyGroup")
        for key, value in {
            "TargetFramework": "net10.0",
            "EnableDefaultCompileItems": "false",
            "ImplicitUsings": "enable",
            "Nullable": "disable",
            "AllowUnsafeBlocks": "true",
            "NuGetAudit": "false",
        }.items():
            ET.SubElement(properties, key).text = value
        items = ET.SubElement(project, "ItemGroup")
        for file in files:
            ET.SubElement(items, "Compile", Include=str(ROOT / file))
        for config in sorted(ROOT.rglob(".editorconfig")):
            if not any(part in {"bin", "obj", ".git", "node_modules"} for part in config.relative_to(ROOT).parts):
                ET.SubElement(items, "EditorConfigFiles", Include=str(config))
        path = Path(directory) / "Formatting.csproj"
        ET.ElementTree(project).write(path, encoding="utf-8", xml_declaration=True)
        run(["dotnet", "restore", str(path), "--verbosity", "quiet"])
        command = ["dotnet", "format", "style", str(path), "--no-restore", "--diagnostics", "IDE0011", "--severity", "info", "--verbosity", "minimal"]
        if args.check:
            command.append("--verify-no-changes")
        run(command)
    # Batches avoid the Windows command-line length limit; paths are passed without a shell.
    for start in range(0, len(files), 100):
        command = ["dotnet", "csharpier", "check" if args.check else "format", "--include-generated"]
        if not args.check:
            command.append("--no-cache")
        run(command + files[start : start + 100])
    print(f"{'Checked' if args.check else 'Formatted'} all {len(files)} repository C# files.")


if __name__ == "__main__":
    try:
        main()
    except subprocess.CalledProcessError as error:
        raise SystemExit(error.returncode)
