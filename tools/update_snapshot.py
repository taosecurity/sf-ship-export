"""Refreshes one of the copies in vendor/ from a commit of its own repo.

    python -I tools/update_snapshot.py sf-save-reader --repo <clone> --ref v0.9.0
    python -I tools/update_snapshot.py sf-mod-check   --repo <clone> --ref v0.36.0

The files come from the repo's history, never its working tree. vendor/<name>.files.json lists the commit and each file's
SHA-256, and a test checks that list, so an edit to a copied file fails the tests. Fix the tool itself, then copy again.
Adapted from SF Content Explorer's tools/update_snapshot.py.
Exit 0 = done, 1 = stopped (nothing replaced).
"""
import argparse
import hashlib
import io
import json
import shutil
import subprocess
import sys
import tarfile
from pathlib import Path

VENDOR = Path(__file__).resolve().parent.parent / "vendor"
# name -> (where it comes from, the paths taken)
SOURCES = {
    "sf-save-reader": ("https://github.com/taosecurity/sf-save-reader", ["LICENSE", "*.cs", ":(exclude)tests", ":(exclude)Program.cs"]),
    "sf-mod-check": ("https://github.com/taosecurity/sf-mod-check", ["LICENSE", "NOTICE", "data", "src"]),
}


def git(repo, *args):
    done = subprocess.run(["git", "-C", str(repo), *args], capture_output=True)
    if done.returncode != 0:
        raise SystemExit(f"RESULT: STOPPED (git {args[0]} failed in {repo}: {done.stderr.decode('utf-8', 'replace').strip()})")
    return done.stdout


def main():
    ap = argparse.ArgumentParser(description="Refresh a copy in vendor/.")
    ap.add_argument("name", choices=SOURCES)
    ap.add_argument("--repo", required=True)
    ap.add_argument("--ref", required=True, help="a tag or a commit")
    a = ap.parse_args()
    source, taken = SOURCES[a.name]
    commit = git(a.repo, "rev-parse", "--verify", f"{a.ref}^{{commit}}").decode().strip()
    files = {}
    with tarfile.open(fileobj=io.BytesIO(git(a.repo, "-c", "core.autocrlf=false", "archive", "--format=tar", commit, "--", *taken))) as tar:
        for member in tar:
            if member.isfile():
                files[member.name] = tar.extractfile(member).read()
    folder = VENDOR / a.name
    if folder.exists():
        shutil.rmtree(folder)
    for path, data in files.items():
        (folder / path).parent.mkdir(parents=True, exist_ok=True)
        (folder / path).write_bytes(data)
    listing = {"source": source, "ref": a.ref, "commit": commit, "files": {p: hashlib.sha256(files[p]).hexdigest() for p in sorted(files)}}
    (VENDOR / f"{a.name}.files.json").write_text(json.dumps(listing, indent=2) + "\n", encoding="utf-8", newline="\n")
    print(f"RESULT: OK, {len(files)} files from {a.name} {a.ref} ({commit[:7]})")


if __name__ == "__main__":
    sys.exit(main())
