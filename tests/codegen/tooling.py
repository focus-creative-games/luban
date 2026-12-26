"""Exercise the public Agent CLI with a smoke table."""
import json
from pathlib import Path
import subprocess


CONF = Path("tests/fixtures/smoke/luban.conf").resolve()


def release_dll(project):
    return Path(f"src/{project}/bin/Release/net10.0/{project}.dll").resolve()


def agent(mode, *options):
    output = subprocess.check_output(
        ["dotnet", release_dll("Luban.Agent"), mode, "--conf", CONF, "-t", "all", *options]
    )
    report = json.loads(output)
    assert report["ok"] and report["command"] == mode, report
    return report["result"]


if __name__ == "__main__":
    assert "describe" in agent("capabilities")["modes"]
    assert agent("validate")["validated"]
    assert agent("schema")["tables"][0]["name"] == "TbItem"
    assert agent("list-tables")[0]["index"] == "id"
    assert agent("describe", "--name", "TbItem")["table"]["valueType"] == "Item"
