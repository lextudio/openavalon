#!/usr/bin/env bash
# Fails unless every package in a folder has the metadata nuget.org asks for: a README with a real version in its example, a
# 128x128 icon, tags, a copyright, release notes, a description, a license expression, a project URL and a repository
# commit, and our license, the third-party notices and the licenses of the sources it is built from. A published version
# cannot be corrected afterwards.
# Usage: check-package-metadata.sh <feed folder> <version>
set -euo pipefail
python3 - "$1" "$2" <<'PY'
import glob, os, struct, sys, zipfile
import xml.etree.ElementTree as ET
feed, version = sys.argv[1:]
packages = sorted(glob.glob(os.path.join(feed, f"OpenAvalon.*.{version}.nupkg")))
failed = not packages
if not packages:
    print(f"No OpenAvalon packages at {version} in {feed}", file=sys.stderr)
for path in packages:
    problems = []
    with zipfile.ZipFile(path) as package:
        names = set(package.namelist())
        nuspec = ET.fromstring(package.read(next(n for n in names if n.endswith(".nuspec") and "/" not in n)))
        metadata = {e.tag.split("}")[1]: e for e in nuspec[0]}
        text = lambda key: (metadata[key].text or "").strip() if key in metadata else ""
        for key in ("description", "authors", "projectUrl", "copyright", "tags", "releaseNotes", "readme", "icon"):
            if not text(key):
                problems.append(f"no {key}")
        if "license" not in metadata or metadata["license"].get("type") != "expression":
            problems.append("no license expression")
        if "repository" not in metadata or not metadata["repository"].get("commit"):
            problems.append("no repository commit")
        if text("readme"):
            readme = package.read(text("readme")).decode("utf-8") if text("readme") in names else ""
            if f'OpenAvalon.Sdk/{version}"' not in readme or "{VERSION}" in readme:
                problems.append("the README does not name this version")
        if text("icon"):
            icon = package.read(text("icon")) if text("icon") in names else b""
            if icon[:8] != b"\x89PNG\r\n\x1a\n" or struct.unpack(">II", icon[16:24]) != (128, 128):
                problems.append("the icon is not a 128x128 PNG")
        for notice in ("LICENSE", "THIRD-PARTY-NOTICES.md", "LibreWPF/LICENSE.TXT", "LibreWinForms/LICENSE.TXT", "ProGPU/LICENSE", "PrintingTools/LICENSE"):
            if f"notices/{notice}" not in names:
                problems.append(f"no notices/{notice}")
    print(f"{os.path.basename(path)}: {', '.join(problems) or 'ok'}")
    failed |= bool(problems)
sys.exit(failed)
PY
