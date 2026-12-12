"""Exercise the public Agent CLI and MCP stdio interface with the same table."""
import json
import os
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


def mcp_list_tables():
    with subprocess.Popen(
        ["dotnet", release_dll("Luban.Mcp")],
        stdin=subprocess.PIPE, stdout=subprocess.PIPE, encoding="utf-8",
        env={**os.environ, "LUBAN_AGENT_DLL": str(release_dll("Luban.Agent"))},
    ) as server:
        def send(message):
            server.stdin.write(json.dumps({"jsonrpc": "2.0", **message}) + "\n")
            server.stdin.flush()

        def request(request_id, method, params):
            send({"id": request_id, "method": method, "params": params})
            while line := server.stdout.readline():
                reply = json.loads(line)
                if reply.get("id") == request_id:
                    assert "result" in reply, reply
                    return reply["result"]
            raise RuntimeError(f"MCP server closed stdout during {method}")

        try:
            info = request(1, "initialize", {
                "protocolVersion": "2025-06-18", "capabilities": {},
                "clientInfo": {"name": "luban-ci", "version": "1"},
            })
            assert "tools" in info["capabilities"], info
            send({"method": "notifications/initialized"})
            tools = request(2, "tools/list", {})["tools"]
            names = {tool["name"] for tool in tools}
            assert "list_tables" in names, names
            result = request(3, "tools/call", {
                "name": "list_tables", "arguments": {"conf": str(CONF)},
            })
            assert not result.get("isError"), result
            response = json.loads(result["content"][0]["text"])
            assert response["ok"] and response["report"]["result"][0]["fullName"] == "TbItem", response
        finally:
            server.stdin.close()
            if server.poll() is None:
                server.terminate()


if __name__ == "__main__":
    assert "describe" in agent("capabilities")["modes"]
    assert agent("validate")["validated"]
    assert agent("schema")["tables"][0]["name"] == "TbItem"
    assert agent("list-tables")[0]["index"] == "id"
    assert agent("describe", "--name", "TbItem")["table"]["valueType"] == "Item"
    mcp_list_tables()
