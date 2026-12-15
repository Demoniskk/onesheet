"""Adds (or replaces) one version in manifest.json, newest first. Used by .github/workflows/release.yml.

usage: update_manifest.py <manifest> <version> <zip url> <md5> <target abi> <changelog>
"""
import datetime
import json
import sys


def update(manifest, version, url, checksum, target_abi, changelog):
    plugin = manifest[0]
    plugin["versions"] = [v for v in plugin["versions"] if v["version"] != version]
    plugin["versions"].insert(0, {
        "version": version,
        "changelog": changelog,
        "targetAbi": target_abi,
        "sourceUrl": url,
        "checksum": checksum,
        "timestamp": datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ"),
    })
    plugin["versions"].sort(key=lambda v: tuple(int(x) for x in v["version"].split(".")), reverse=True)
    return manifest


if __name__ == "__main__":
    path, *fields = sys.argv[1:]
    if len(fields) != 5:
        sys.exit(__doc__)
    with open(path, encoding="utf-8") as f:
        data = json.load(f)
    with open(path, "w", encoding="utf-8") as f:
        json.dump(update(data, *fields), f, indent=2)
        f.write("\n")
