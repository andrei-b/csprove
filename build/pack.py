"""Pack the distributable projects into a local NuGet feed after a Release build."""
from pathlib import Path
import subprocess

root = Path(__file__).resolve().parents[1]
for project in ("Contracts", "Runtime", "Instrumentation", "Verification", "Verifier"):
    subprocess.run(["dotnet", "pack", project, "-c", "Release", "--no-build",
                    "-o", root / "artifacts/packages"], cwd=root, check=True)
