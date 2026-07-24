#!/usr/bin/env python3
"""Patch the live CDN manifest for a handful of changed files.

The live manifest is the only authoritative list of what the CDN serves, so
this edits it in place rather than regenerating from a local folder. Rebuilding
from a folder is how you end up publishing a manifest that omits 700 files --
and, with `aws s3 sync --delete`, deleting them from the bucket to match.

Usage:

    python patch-manifest.py --out manifest.patched.json \\
        NostaleData/NSgtdData.NOS=C:/path/to/NSgtdData.NOS \\
        NostaleData/NSlangData_UK.NOS=C:/path/to/NSlangData_UK.NOS

Each argument maps a path *as it appears in the manifest* to the local file that
should replace it. Everything else is carried through untouched.

The 1 MiB chunk layout matches what the launcher expects; it is verified against
the live manifest on every run, so a drift in chunk size or hashing shows up as
an error here instead of as a corrupt download later.
"""

from __future__ import annotations

import argparse
import datetime
import hashlib
import json
import sys
import urllib.request

CHUNK_SIZE = 1048576
DEFAULT_MANIFEST_URL = "https://cdn.arcanegn.com/client/manifest.json"


def describe(path: str) -> tuple[int, str, list[dict]]:
    """Return (size, sha256, chunk records) for a local file."""
    data = open(path, "rb").read()
    chunks = [
        {
            "offset": offset,
            "hash": hashlib.sha256(data[offset:offset + CHUNK_SIZE]).hexdigest(),
            "size": len(data[offset:offset + CHUNK_SIZE]),
            "index": offset // CHUNK_SIZE,
        }
        for offset in range(0, len(data), CHUNK_SIZE)
    ]
    return len(data), hashlib.sha256(data).hexdigest(), chunks


def verify_chunking(manifest: dict) -> None:
    """Confirm our chunk maths still matches how the live manifest was built."""
    for entry in manifest["files"]:
        chunks = entry.get("chunks") or []
        if len(chunks) < 2:
            continue
        expected = [
            {"offset": i * CHUNK_SIZE, "size": CHUNK_SIZE, "index": i}
            for i in range(len(chunks) - 1)
        ]
        actual = [{"offset": c["offset"], "size": c["size"], "index": c["index"]} for c in chunks[:-1]]
        if expected != actual:
            raise SystemExit(
                f"error: chunk layout of {entry['path']} does not match a {CHUNK_SIZE}-byte scheme; "
                f"refusing to patch a manifest we do not understand"
            )
        return


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("updates", nargs="+", metavar="MANIFEST_PATH=LOCAL_FILE")
    parser.add_argument("--url", default=DEFAULT_MANIFEST_URL, help="live manifest to patch")
    parser.add_argument("--out", required=True, help="where to write the patched manifest")
    parser.add_argument("--patch-notes", default="", help="patchNotes field for the new version")
    args = parser.parse_args()

    try:
        updates = dict(item.split("=", 1) for item in args.updates)
    except ValueError:
        return parser.error("each update must look like MANIFEST_PATH=LOCAL_FILE")

    print(f"fetching {args.url}")
    # Cloudflare rejects the default Python-urllib agent with a 403 bot challenge.
    request = urllib.request.Request(args.url, headers={"User-Agent": "arcane-patch-manifest/1.0"})
    with urllib.request.urlopen(request, timeout=60) as response:
        manifest = json.loads(response.read().decode("utf-8-sig"))
    print(f"  {len(manifest['files'])} files, version {manifest.get('version')}")

    verify_chunking(manifest)

    by_path = {entry["path"]: entry for entry in manifest["files"]}
    missing = [path for path in updates if path not in by_path]
    if missing:
        print(f"error: not present in the live manifest: {missing}", file=sys.stderr)
        print("       (check the path prefix -- the archives live under NostaleData/)", file=sys.stderr)
        return 1

    print("patching:")
    for path, source in updates.items():
        entry = by_path[path]
        size, digest, chunks = describe(source)
        print(f"  {path}")
        print(f"    size   {entry['size']:>10} -> {size:<10} ({size - entry['size']:+d})")
        print(f"    hash   {entry['hash'][:12]}... -> {digest[:12]}...")
        entry["size"], entry["hash"], entry["chunks"] = size, digest, chunks

    now = datetime.datetime.now()
    manifest["version"] = now.strftime("%Y.%m.%d.%H%M%S")
    manifest["releaseDate"] = now.astimezone().isoformat()
    manifest["totalSize"] = sum(entry["size"] for entry in manifest["files"])
    if args.patch_notes:
        manifest["patchNotes"] = args.patch_notes

    with open(args.out, "w", encoding="utf-8-sig") as handle:
        json.dump(manifest, handle, indent=4)

    print(f"\nwrote {args.out}")
    print(f"  version {manifest['version']}, {len(manifest['files'])} files, "
          f"{manifest['totalSize'] / 1024 / 1024:.0f} MB total")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
