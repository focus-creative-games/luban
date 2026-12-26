"""Process-level Agent CLI checks.

Build src/Luban.sln first. Uses only the Python standard library and temporary inputs.
"""
import argparse
import json
from pathlib import Path
import shutil
import subprocess
import tempfile


ROOT = Path(__file__).resolve().parents[2]


def dll(project, configuration):
    path = ROOT / "src" / project / "bin" / configuration / "net10.0" / f"{project}.dll"
    assert path.is_file(), f"Build {path} first"
    return str(path)


def report_in(text):
    decoder = json.JSONDecoder()
    found = None
    pos = 0
    while pos < len(text):
        pos = text.find("{", pos)
        if pos < 0:
            break
        try:
            value, count = decoder.raw_decode(text[pos:])
            if isinstance(value, dict) and "ok" in value and "exitCode" in value:
                found = value
            pos += count
        except ValueError:
            pos += 1
    assert found is not None, text
    return found


def run_agent(agent, request, expected=0):
    proc = subprocess.run(["dotnet", agent, "--requestStdin"], input=json.dumps(request, ensure_ascii=False),
                          capture_output=True, text=True, encoding="utf-8", cwd=ROOT, timeout=30)
    result = json.loads(proc.stdout)
    assert proc.returncode == expected, (proc.returncode, result, proc.stderr)
    assert result["exitCode"] == expected, result
    return result


def cli(agent, *arguments, expected=0):
    proc = subprocess.run(["dotnet", agent, *arguments], capture_output=True, text=True,
                          encoding="utf-8", cwd=ROOT, timeout=30)
    assert proc.returncode == expected, (arguments, proc.stdout, proc.stderr)
    result = json.loads(proc.stdout)
    assert result["exitCode"] == expected, result
    return result


def discovery(agent):
    # Discovery works in an empty directory and never needs a project/configuration.
    capabilities = cli(agent, "capabilities")["result"]
    commands = {c["name"]: c for c in capabilities["commands"]}
    assert set(capabilities["modes"]) == commands.keys()
    assert capabilities["commandCatalogVersion"] == 1
    assert [c["name"] for c in commands.values() if c["writesSource"]] == ["edit"]
    assert cli(agent, "--help")["command"] == "help"
    assert cli(agent)["command"] == "help"
    assert cli(agent, "query", "--help")["result"]["commands"][0]["name"] == "query"
    combined = cli(agent, "request-schema")["result"]
    assert len(combined["oneOf"]) == len(commands)
    output = cli(agent, "response-schema")["result"]
    assert {"version", "ok", "exitCode", "errors"} <= set(output["required"])
    assert output["properties"]["exitCode"]["enum"] == [0, 1, 2, 3, 4]
    for name in commands:
        help_result = cli(agent, "help", "--name", name)["result"]["commands"]
        assert len(help_result) == 1 and help_result[0]["name"] == name
        assert all(option["description"] and "`" not in option["type"] for option in help_result[0]["options"])
        schema = cli(agent, "request-schema", "--name", name)["result"]
        assert schema["additionalProperties"] is False
        assert schema["properties"]["mode"]["const"] == name
        assert schema["examples"] == [help_result[0]["stdinExample"]]
        assert ("conf" in schema["required"]) == commands[name]["requiresProject"]
        assert "cancelFile" not in schema["properties"]
    query_schema = cli(agent, "request-schema", "--name", "query")["result"]["properties"]["query"]
    assert query_schema["required"] == ["table"]
    assert query_schema["properties"]["limit"]["maximum"] == 1000
    assert query_schema["properties"]["filters"]["items"]["properties"]["op"]["default"] == "eq"
    edit_schema = cli(agent, "request-schema", "--name", "edit")["result"]
    assert len(edit_schema["oneOf"]) == 2
    assert edit_schema["properties"]["edits"]["maxItems"] == 1000
    assert edit_schema["properties"]["edits"]["items"]["required"] == ["table"]
    cli(agent, "help", "--name", "not-a-command", expected=3)
    cli(agent, "request-schema", "--name", "not-a-command", expected=3)
    cli(agent, "query", "--unknown", expected=3)
    run_agent(agent, {"mode": "query", "conf": "missing.conf", "edits": []}, expected=3)
    run_agent(agent, {"mode": "edit", "conf": "missing.conf", "cancelFile": "cancel"}, expected=3)
    run_agent(agent, {"mode": "help", "name": "query"})
    run_agent(agent, {"mode": "request-schema", "name": "edit"})
    print("Agent discovery: command catalog, help aliases, typed schemas and invalid requests passed")


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--configuration", default="Debug")
    args = parser.parse_args()
    agent, luban = dll("Luban.Agent", args.configuration), dll("Luban", args.configuration)
    discovery(agent)
    with tempfile.TemporaryDirectory(prefix="luban-agent-") as temporary:
        # Run both hosts with an unrelated DLL beside the executable. Directory scanning
        # would attempt to load this invalid assembly before processing any configuration.
        def isolated_host(path):
            host = Path(path)
            folder = Path(temporary) / host.stem
            shutil.copytree(host.parent, folder)
            (folder / "Luban.Unlisted.dll").write_bytes(b"not a managed assembly")
            return str(folder / host.name)

        agent, luban = isolated_host(agent), isolated_host(luban)
        root = Path(temporary) / "项目 配置"
        (root / "Defines").mkdir(parents=True)
        (root / "Data").mkdir()
        conf = root / "luban.conf"
        conf.write_text(json.dumps({
            "groups": [{"names": ["s"], "default": True}], "dataDir": "Data",
            "schemaFiles": [{"fileName": "Defines", "type": ""}],
            "targets": [{"name": "server", "manager": "Tables", "groups": ["s"], "topModule": "cfg"}],
            "profiles": {"ci": {"target": "server", "requiredChecks": ["type", "index", "ref"],
                "maxDiagnostics": 20, "codeTargets": ["schema-json"], "dataTargets": ["json"],
                "outputCodeDir": "Generated Code", "outputDataDir": "Generated Data"}}
        }), encoding="utf-8")
        (root / "Defines" / "schema.xml").write_text('''<module name="">
          <bean name="Item"><var name="id" type="int"/><var name="name" type="string"/></bean>
          <bean name="Reward"><var name="id" type="int"/><var name="item" type="int#ref=TbItem"/></bean>
          <table name="TbItem" value="Item" input="*@item.json"/>
          <table name="TbReward" value="Reward" input="*@reward.json"/>
        </module>''', encoding="utf-8")
        item_file = root / "Data" / "item.json"
        original = '[{"id":1,"name":"剑 {测试} \\\"quoted\\\""},{"id":2,"name":"shield"}]'
        item_file.write_text(original, encoding="utf-8")
        (root / "Data" / "reward.json").write_text('[{"id":10,"item":1}]', encoding="utf-8")
        base = {"conf": str(conf), "profile": "ci"}
        validation = run_agent(agent, {**base, "mode": "validate"})
        assert validation["validation"]["requirementsSatisfied"]
        assert validation["validation"]["scope"]["profile"] == "ci"
        query = {"table": "TbItem", "key": 1, "fields": ["/name"]}
        data = run_agent(agent, {**base, "mode": "query", "query": query})
        assert data["result"]["records"][0]["value"]["/name"].startswith("剑")
        location = run_agent(agent, {**base, "mode": "locate", "query": query})
        assert location["result"]["records"][0]["sources"]["/name"]["path"] == '$[0]["name"]'
        assert not (root / "Generated Data").exists()
        schema = run_agent(agent, {**base, "mode": "schema", "options": {"requiredChecks": []}})
        assert schema["result"]["version"] == 3
        assert not schema["validation"]["completed"]
        references = run_agent(agent, {**base, "mode": "references", "reference": {"table": "TbItem", "key": 1}})
        assert references["result"]["total"] == 1
        snapshot = run_agent(agent, {**base, "mode": "snapshot"})
        baseline = root / "baseline.json"
        baseline.write_text(json.dumps(snapshot, ensure_ascii=False), encoding="utf-8")
        diff = run_agent(agent, {**base, "mode": "diff", "baseline": str(baseline)})
        assert not diff["result"]["hasChanges"]
        preview = run_agent(agent, {**base, "mode": "preview", "changes": [
            {"op": "removeRecord", "table": "TbItem", "key": 1}]}, expected=1)
        assert preview["result"]["totalImpacts"] == 1
        assert any(e.get("rule") == "ref" for e in preview["errors"])
        duplicate = run_agent(agent, {**base, "mode": "preview", "changes": [
            {"op": "addRecord", "table": "TbItem", "value": {"id": 1, "name": "duplicate"}}]}, expected=1)
        assert not duplicate["result"]["candidateIndexed"]
        assert duplicate["result"]["diffUnavailableReason"]
        assert item_file.read_text(encoding="utf-8") == original
        missing = run_agent(agent, {**base, "mode": "validate", "options": {"requiredChecks": ["path"]}}, expected=1)
        assert missing["validation"]["requiredChecksMissing"] == ["path"]
        run_agent(agent, {**base, "mode": "validate", "options": {"maxDiagnostics": 0}}, expected=3)
        generated = subprocess.run(["dotnet", luban, "--conf", str(conf), "--profile", "ci", "--strict", "--errorFormat", "json"],
                                   capture_output=True, text=True, encoding="utf-8", cwd=ROOT, timeout=30)
        assert generated.returncode == 0, generated.stderr
        assert report_in(generated.stderr)["ok"]
        assert (root / "Generated Code" / "schema.json").is_file()
        assert (root / "Generated Data" / "tbitem.json").is_file()
        edits = [{"table": "TbItem", "key": 1, "path": "/name", "value": "CLI 新名 {braces} \"quotes\""}]
        planned = run_agent(agent, {**base, "mode": "edit", "edits": edits, "editOptions": {"dryRun": True}})
        assert not planned["result"]["applied"] and planned["result"]["dryRun"]
        assert item_file.read_text(encoding="utf-8") == original
        version = planned["result"]["files"][0]["beforeHash"]
        saved = run_agent(agent, {**base, "mode": "edit", "edits": edits,
            "editOptions": {"expectedFileHashes": {str(item_file): version}}})
        assert saved["result"]["applied"] and saved["result"]["commitState"] == "committed"
        assert json.loads(item_file.read_text(encoding="utf-8"))[0]["name"] == "CLI 新名 {braces} \"quotes\""
        edited_bytes = item_file.read_bytes()
        failed = run_agent(agent, {**base, "mode": "edit", "edits": [
            {"table": "TbItem", "key": 1, "path": "/id", "value": 2}]}, expected=1)
        assert not failed["result"]["applied"] and item_file.read_bytes() == edited_bytes
        print("Agent/CLI: query, source, schema, profiles, validation, diff and preview passed")
        print("Agent edit: guarded dry-run, write-through and invalid-batch refusal passed")



if __name__ == "__main__":
    main()
