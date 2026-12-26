import hashlib
import json
import os
from sync_unity import sync
import subprocess
from pathlib import Path

root = Path(__file__).resolve().parents[1]
artifacts = root / "artifacts"
(artifacts / "tmp").mkdir(parents=True, exist_ok=True)
env = dict(os.environ, TMPDIR=str(artifacts / "tmp"), DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER="1")
subprocess.run(["dotnet", "build", "src/SA.Humanoid/SA.Humanoid.csproj", "--configuration", "Release", "--disable-build-servers", "-m:1", "-p:UseSharedCompilation=false"], cwd=root, env=env, check=True, stdout=subprocess.DEVNULL)
built = root / "src/SA.Humanoid/bin/Release/netstandard2.1/SA.Humanoid.dll"
sync(False)
sha = hashlib.sha256(built.read_bytes()).hexdigest()
print(json.dumps({"sha256": sha}))
