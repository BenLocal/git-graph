"""Exercise symbol search in a published GitGraph executable."""

import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile


SAMPLES = {
    "cs": "class AotProbe {}",
    "go": "package probe\nfunc AotProbe() {}",
    "rs": "fn AotProbe() {}",
    "java": "class AotProbe {}",
    "c": "int AotProbe(void) { return 0; }",
    "cpp": "class AotProbe {};",
    "py": "def AotProbe(): pass",
    "js": "function AotProbe() {}",
    "ts": "function AotProbe() {}",
    "tsx": "function AotProbe() {}",
    "zig": "pub fn AotProbe() void {}",
}


def check(executable):
    with tempfile.TemporaryDirectory() as tmp:
        root = Path(tmp).resolve()
        folder = root / "samples"
        folder.mkdir()
        for extension, source in SAMPLES.items():
            (folder / f"sample.{extension}").write_text(source + "\n", encoding="utf-8")
        tab = f"folder:{folder}"
        state = root / "state.json"
        state.write_text(json.dumps({
            "activeWorkspaceId": "test",
            "workspaces": [{"id": "test", "name": "Test", "folders": [str(folder)],
                            "openTabs": [tab], "activeTab": tab}],
        }), encoding="utf-8")
        image = root / "snapshot.png"
        env = dict(os.environ, GITGRAPH_STATE=str(state), GITGRAPH_SNAPSHOT=str(image),
                   GITGRAPH_SNAPSHOT_SEARCH="symbols:AotProbe")
        result = subprocess.run([executable], env=env, check=True, stdout=subprocess.PIPE,
                                text=True, timeout=60)
        print(result.stdout, end="")
        if f"snapshot: {len(SAMPLES)} search results" not in result.stdout.splitlines():
            raise SystemExit("Expected one symbol per grammar")
        if not image.is_file() or not image.stat().st_size:
            raise SystemExit("Missing symbol search snapshot")


if __name__ == "__main__":
    check(sys.argv[1])
