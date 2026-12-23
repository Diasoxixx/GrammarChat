"""Makes dist/latest.zip (the plugin) and dist/repo.json (what Dalamud reads). Run by the GitHub workflow after a build."""
import json, os, re, time, zipfile
from pathlib import Path

repo = os.environ["GITHUB_REPOSITORY"]
branch = os.environ.get("GITHUB_REF_NAME", "main")
out = Path("bin/Release")
dist = Path("dist")
dist.mkdir(exist_ok=True)

manifest = json.loads((out / "GrammarChat.json").read_text(encoding="utf-8-sig"))
version = manifest["AssemblyVersion"]

# Once installed, Dalamud reads the icon and links from the manifest inside the zip, not from repo.json.
manifest.update({
    "RepoUrl": f"https://github.com/{repo}",
    "IconUrl": f"https://raw.githubusercontent.com/{repo}/{branch}/images/icon.png",
})

with zipfile.ZipFile(dist / "latest.zip", "w", zipfile.ZIP_DEFLATED) as z:
    for name in ("GrammarChat.dll", "GrammarChat.deps.json"):
        z.write(out / name, name)
    z.writestr("GrammarChat.json", json.dumps(manifest, indent=2))
    z.write("images/icon.png", "images/icon.png")

# The newest entry of the changelog becomes the release notes.
entry = re.split(r"^# ", Path("CHANGELOG.md").read_text(encoding="utf-8"), flags=re.M)[1]
notes = entry.split("\n", 1)[1].strip()

link = f"https://github.com/{repo}/releases/download/v{version}/latest.zip"
manifest.update({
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
(dist / "version.txt").write_text(version)
(dist / "notes.md").write_text(notes, encoding="utf-8")
print("Packaged", version)
