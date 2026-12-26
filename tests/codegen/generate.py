"""Generate fresh inputs for the CI toolchain jobs (run from the repository root)."""
import argparse
import json
from pathlib import Path
import shutil
import subprocess
import tempfile


def check_cli_validation(dll):
    for case, expected_code in [("pass", 0), ("fail", 1)]:
        conf = Path("tests/fixtures/validators/range") / case / "luban.conf"
        result = subprocess.run(
            ["dotnet", str(dll), "--conf", str(conf), "-t", "all", "-f",
             "--strict", "--locale", "en", "--errorFormat", "json"],
            stderr=subprocess.PIPE,
        )
        report = json.loads(result.stderr)
        errors = [error["code"] for error in report["errors"]]
        expected_errors = ["error.validator.range.out_of_range"] if expected_code else []
        if (result.returncode, report["exitCode"], report["ok"], errors) != (
            expected_code, expected_code, expected_code == 0, expected_errors
        ):
            raise RuntimeError(f"Unexpected CLI validation result for {case}: {report}")
        validation = report["validation"]
        assert validation["completed"] and not validation["truncated"], validation
        assert validation["validationPassed"] == (expected_code == 0), validation
        if expected_code:
            error, = report["errors"]
            assert error["rule"] == "range" and error["fieldPath"] == "hp", error
            assert error["recordKey"] == {"id": 1} and error["actualValue"] == 999, error


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("dll", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    output = args.output.resolve()
    output.mkdir(parents=True, exist_ok=True)
    if any(output.iterdir()):
        parser.error("Choose an empty output directory for the generated files")

    smoke = Path("tests/fixtures/smoke")
    check_cli_validation(args.dll)

    def generate(fixture, kind, targets, options=(), destination=output):
        command = ["dotnet", str(args.dll), "--conf", str(fixture / "luban.conf"), "-t", "all"]
        dir_option = "outputCodeDir" if kind == "-c" else "outputDataDir"
        for target in targets:
            command.extend([kind, target, "-x", f"{target}.{dir_option}={destination / target}"])
        for option in options:
            command.extend(["-x", option])
        subprocess.run(command, check=True)
        for target in targets:
            if not any(p.is_file() for p in (destination / target).rglob("*")):
                raise RuntimeError(f"No files generated for {target}")

    # Other C# targets and the full data-target goldens run in Luban.Tests.
    generate(smoke, "-c", [
        "cpp-rawptr-bin", "cpp-sharedptr-bin", "cs-protobuf2",
        "cs-protobuf3", "dart-json", "flatbuffers", "go-bin",
        "go-json", "javascript-bin", "javascript-json",
        "lua-bin", "lua-lua", "php-json", "protobuf2", "protobuf3", "python-json",
        "schema-json", "typescript-protobuf",
    ], ["lubanGoModule=demo/luban"])
    generate(smoke, "-d", [
        "bin", "json", "lua", "protobuf2-bin", "protobuf3-bin", "flatbuffers-json",
    ])
    schema = json.loads((output / "schema-json/schema.json").read_text(encoding="utf-8-sig"))
    table, = schema["tables"]
    if (table["name"], table["valueType"], table["index"]) != ("TbItem", "Item", "id"):
        raise ValueError(f"Unexpected exported schema: {table}")

    core = Path("tests/fixtures/core")
    generate(core, "-c", ["java-bin", "java-json", "typescript-bin", "typescript-json"])
    generate(core, "-d", ["bin", "json"], destination=output / "core")

    # Compile sibling namespaces with identical leaf names in both Rust formats.
    with tempfile.TemporaryDirectory() as temp:
        fixture = Path(temp) / "fixture"
        shutil.copytree(smoke, fixture)
        for parent in ("a", "b"):
            (fixture / "Defines" / f"{parent}.xml").write_text(
                f'<module name="{parent}.common"><bean name="Row"><var name="id" type="int"/>'
                f'</bean><table name="Tb{parent.upper()}" value="Row" input="rows.json"/></module>',
                encoding="utf-8",
            )
        generate(fixture, "-c", ["rust-bin", "rust-json"],
                 ["rust-bin.runtimeCratePath=../../runtime/luban_lib"])


if __name__ == "__main__":
    main()
