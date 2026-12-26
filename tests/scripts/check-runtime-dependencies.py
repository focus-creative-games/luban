"""Prevent ambient execution dependencies from returning to the C# runtime."""
from pathlib import Path
import re


ROOT = Path(__file__).resolve().parents[2]
RULE = re.compile(
    r"\bPipelineScope\b|\bGenerationContext\s*\.\s*(?:Current(?:CodeTarget)?|GlobalConf)\b"
    r"|\bEnvManager\s*\.\s*Current\b|\b\w+Manager\s*\.\s*Ins\b"
    r"|\bAsyncLocal\s*<|\[ThreadStatic\]"
    r"|\bMessageCatalog\s*\.\s*Init\b"
    r"|\bstatic\s+[^(){};=\n]+\{\s*get\s*;\s*(?:(?:private|internal|protected)\s+)?set\s*;"
    r"|^[ \t]*(?:public|internal|private|protected)\s+static\s+(?!readonly\b|class\b)"
    r"(?:volatile\s+)?[\w.<>?,\[\] ]+\s+\w+\s*(?:=(?!>)|;)",
    re.MULTILINE,
)
# Allocation-only thread-local buffers are not business execution state.
EXCEPTIONS = {"Luban.Core/Serialization/ThreadLocalTemporalByteBufPool.cs"}


def main():
    violations = []
    for path in sorted((ROOT / "src").rglob("*.cs")):
        relative = path.relative_to(ROOT / "src")
        if any(part in {"bin", "obj", "RuntimeSupport"} for part in relative.parts):
            continue
        content = path.read_text(encoding="utf-8-sig")
        for match in RULE.finditer(content):
            if relative.as_posix() in EXCEPTIONS and (
                match.group() == "[ThreadStatic]"
                or match.group().strip() in {"private static ByteBufPool s_pool;", "private static ByteBuf s_fastBuf;"}
            ):
                continue
            line = content.count("\n", 0, match.start()) + 1
            violations.append(f"{relative}:{line}: {match.group()}")
    if violations:
        raise SystemExit("Ambient execution dependencies are forbidden:\n" + "\n".join(violations))
    print("Runtime dependencies: no ambient session, manager accessors or thread-local execution state.")


if __name__ == "__main__":
    main()
