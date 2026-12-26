"""Process-level Agent/CLI checks; add --mcp to exercise the real MCP stdio protocol.

Build src/Luban.sln first. Uses only the Python standard library and temporary inputs.
"""
import argparse
import json
import os
from pathlib import Path
import queue
import subprocess
import tempfile
import threading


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


class McpClient:
    def __init__(self, mcp):
        self.proc = subprocess.Popen(["dotnet", mcp], stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                                     stderr=subprocess.DEVNULL, text=True, encoding="utf-8", cwd=ROOT)
        self.lines = queue.Queue()
        self.reader = threading.Thread(target=lambda: [self.lines.put(line) for line in self.proc.stdout], daemon=True)
        self.reader.start()
        self.identifier = 0
        self.call("initialize", {"protocolVersion": "2025-03-26", "capabilities": {},
                                 "clientInfo": {"name": "luban-integration", "version": "1"}})
        self.send({"jsonrpc": "2.0", "method": "notifications/initialized"})

    def send(self, value):
        self.proc.stdin.write(json.dumps(value, ensure_ascii=False) + "\n")
        self.proc.stdin.flush()

    def call(self, method, params):
        self.identifier += 1
        self.send({"jsonrpc": "2.0", "id": self.identifier, "method": method, "params": params})
        while True:
            value = json.loads(self.lines.get(timeout=30))
            if value.get("id") == self.identifier:
                assert "error" not in value, value
                return value["result"]

    def tool(self, name, arguments):
        value = self.call("tools/call", {"name": name, "arguments": arguments})
        assert not value.get("isError"), value
        return json.loads(next(c["text"] for c in value["content"] if c["type"] == "text"))

    def close(self):
        self.proc.kill()
        self.proc.wait(timeout=10)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--configuration", default="Debug")
    parser.add_argument("--mcp", action="store_true")
    args = parser.parse_args()
    agent, luban = dll("Luban.Agent", args.configuration), dll("Luban", args.configuration)
    with tempfile.TemporaryDirectory(prefix="luban-agent-") as temporary:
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
        edits = [{"table": "TbItem", "key": 1, "path": "/name", "value": "CLI edited"}]
        planned = run_agent(agent, {**base, "mode": "edit", "edits": edits, "editOptions": {"dryRun": True}})
        assert not planned["result"]["applied"] and planned["result"]["dryRun"]
        assert item_file.read_text(encoding="utf-8") == original
        version = planned["result"]["files"][0]["beforeHash"]
        saved = run_agent(agent, {**base, "mode": "edit", "edits": edits,
            "editOptions": {"expectedFileHashes": {str(item_file): version}}})
        assert saved["result"]["applied"] and saved["result"]["commitState"] == "committed"
        assert json.loads(item_file.read_text(encoding="utf-8"))[0]["name"] == "CLI edited"
        edited_bytes = item_file.read_bytes()
        failed = run_agent(agent, {**base, "mode": "edit", "edits": [
            {"table": "TbItem", "key": 1, "path": "/id", "value": 2}]}, expected=1)
        assert not failed["result"]["applied"] and item_file.read_bytes() == edited_bytes
        print("Agent/CLI: query, source, schema, profiles, validation, diff and preview passed")
        print("Agent edit: guarded dry-run, write-through and invalid-batch refusal passed")

        if args.mcp:
            client = McpClient(dll("Luban.Mcp", args.configuration))
            try:
                tools = client.call("tools/list", {})["tools"]
                advertised = {t["name"]: t for t in tools}
                assert {"query_data", "locate_source", "preview_changes", "edit_records", "semantic_diff", "find_references", "generate_configured"} <= advertised.keys()
                assert advertised["query_data"]["inputSchema"]["properties"]["query"]["type"] == "object"
                assert not advertised["edit_records"]["annotations"]["readOnlyHint"]
                assert advertised["edit_records"]["annotations"]["destructiveHint"]
                common = {**base, "agentDll": agent}
                result = client.tool("query_data", {**common, "query": query})
                assert result["ok"] and result["report"]["result"]["total"] == 1
                assert result["stdout"] is None
                result = client.tool("preview_changes", {**common, "changes": [
                    {"table": "TbItem", "key": 1, "path": "/name", "value": "新名 {braces} \\\"quotes\\\""}]})
                assert result["ok"] and result["report"]["result"]["diff"]["totalChanges"] == 1
                edits = [{"table": "TbItem", "key": 1, "path": "/name", "value": "MCP 写回"}]
                result = client.tool("edit_records", {**common, "edits": edits, "editOptions": {"dryRun": True}})
                assert result["ok"] and not result["report"]["result"]["applied"]
                version = result["report"]["result"]["files"][0]["beforeHash"]
                result = client.tool("edit_records", {**common, "edits": edits,
                    "editOptions": {"expectedFileHashes": {str(item_file): version}}})
                assert result["ok"] and result["report"]["result"]["applied"]
                assert json.loads(item_file.read_text(encoding="utf-8"))[0]["name"] == "MCP 写回"
                result = client.tool("validate", {**common, "options": {"requiredChecks": ["path"]}})
                assert not result["ok"] and result["exitCode"] == 1
                result = client.tool("generate_configured", {**base, "lubanDll": luban,
                    "options": {"outputCodeDir": "MCP Code", "outputDataDir": "MCP Data"}})
                assert result["ok"], result
                assert (root / "MCP Data" / "tbitem.json").is_file()
                print("MCP: protocol, structured schemas, stdin transport and generation passed")
            finally:
                client.close()


if __name__ == "__main__":
    main()
