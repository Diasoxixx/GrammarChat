"""Puts a finished build into the public download repo: python3 tools/package.py PATH-TO-GrammarChat-Release

Writes latest.zip (the plugin), repo.json (what Dalamud reads) and icon.png there. No source code goes in.
Run after: dotnet build GrammarChat.csproj -c Release -p:Author=Diasoxixx
"""
import json, re, sys, time, zipfile
from pathlib import Path

repo = "Diasoxixx/GrammarChat-Release"
raw = f"https://raw.githubusercontent.com/{repo}/main"
out = Path("bin/Release")
dist = Path(sys.argv[1])

manifest = json.loads((out / "GrammarChat.json").read_text(encoding="utf-8-sig"))
version = manifest["AssemblyVersion"]

with zipfile.ZipFile(dist / "latest.zip", "w", zipfile.ZIP_DEFLATED) as z:
    for name in ("GrammarChat.dll", "GrammarChat.json", "GrammarChat.deps.json"):
        z.write(out / name, name)
    z.write("images/icon.png", "images/icon.png")

# The newest entry of the changelog becomes the release notes.
entry = re.split(r"^# ", Path("CHANGELOG.md").read_text(encoding="utf-8"), flags=re.M)[1]
notes = entry.split("\n", 1)[1].strip()

link = f"{raw}/latest.zip"
manifest.update({
    "RepoUrl": f"https://github.com/{repo}",
    "IconUrl": f"{raw}/icon.png",
    "Changelog": notes,
    "DownloadLinkInstall": link,
    "DownloadLinkUpdate": link,
    "DownloadLinkTesting": link,
    "LastUpdate": int(time.time()),
    "DownloadCount": 0,
    "IsHide": False,
    "IsTestingExclusive": False,
})
(dist / "repo.json").write_text(json.dumps([manifest], indent=2), encoding="utf-8")
(dist / "icon.png").write_bytes(Path("images/icon.png").read_bytes())
print("Packaged", version)
