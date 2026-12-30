"""Builds the packages in dist/:
  - SFShipExport-<version>-win-x64.zip: sf-ship-export.exe, sf-ship-export.com (the terminal
    helper) and the documents, at the top of the zip (no folder inside)
  - SFShipExport-<version>-linux-x64.tar.gz: sf-ship-export, install.sh, its menu entry, its icons and
    the documents, in a folder named like the archive
  - SFShipExport-<version>-source.zip: the committed source of the program (the GPL-3.0 asks for it), without
    our own notes
  - SFShipExport-<version>-SHA256SUMS: the SHA-256 of all three, in the sha256sum format

Run on Windows, from anywhere:  python -I tools\\make_beta_zip.py
The version and the product name come from Directory.Build.props. Each program is published self-contained (no .NET
needed to run it) as one file, and nothing is trimmed, because Mutagen uses reflection. The restore is locked, so a
publish can't change a lock file.
The terminal helper is built with Native AOT, which needs Visual Studio 2022 Build Tools with "Desktop development
with C++". Before zipping, the script checks that the helper starts the program and passes its exit code back.
Add --no-build to package what is already in dist/publish-*.
README.html, the page that Help, Read Me opens, is made from README.md by readme_html.py and goes into both packages.

Adapted from SF Content Explorer's tools/make_beta_zip.py.
"""
import hashlib
import io
import os
import re
import shutil
import subprocess
import sys
import tarfile
import time
import zipfile
from pathlib import Path

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import readme_html  # noqa: E402

ROOT = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), ".."))
COMMAND = "sf-ship-export"
REPO = "https://github.com/taosecurity/sf-ship-export"
# The documents in every package. README.md links to them, and NOTICE points to the copy of sf-mod-check's NOTICE.
DOCS = ("README.md", "AGENTS.md", "CHANGELOG.md", "DEVELOPMENT.md", "PRIVACY.md", "SECURITY.md", "LICENSE", "NOTICE",
        "docs/window.png",  # the picture in README.md
        "vendor/sf-mod-check/NOTICE", "vendor/sf-save-reader/LICENSE",
        # The license texts that NOTICE names, for the libraries in the programs.
        "licenses/ANGLE-LICENSE.txt", "licenses/ChakraPetch-OFL.txt", "licenses/MIT.txt", "licenses/SkiaSharp-HarfBuzzSharp-LICENSE.txt",
        "licenses/SkiaSharp-HarfBuzzSharp-THIRD-PARTY-NOTICES.txt", "licenses/dotnet-LICENSE.txt",
        "licenses/dotnet-THIRD-PARTY-NOTICES.txt")
# In the repo, but not part of the program's source: our own notes, plans, tests by hand, first tries and a check against files that only we have.
NOT_SOURCE = ("NOTES.md", "AUDIT.md", "PLAN.md", "CHANGELOG-private-builds.md", "ideas", "proof", "testplan", "tools/compare_pictures.py")
VS_INSTALLER = os.path.join(os.environ.get("ProgramFiles(x86)", r"C:\Program Files (x86)"), "Microsoft Visual Studio",
                            "Installer")


def prop(name: str) -> str:
    with open(os.path.join(ROOT, "Directory.Build.props"), encoding="utf-8") as f:
        m = re.search(f"<{name}>([^<]+)</{name}>", f.read())
    if not m:
        raise SystemExit(f"Directory.Build.props has no <{name}>.")
    return m.group(1)


def out_dir(*parts: str) -> str:
    return os.path.join(ROOT, "dist", *parts)


def run(cmd: list[str], env: dict) -> None:
    print(">", " ".join(cmd), flush=True)
    r = subprocess.run(cmd, cwd=ROOT, env=env)
    if r.returncode:
        raise SystemExit(f"failed (exit {r.returncode}): {' '.join(cmd)}")


def build() -> None:
    env = dict(os.environ)
    if not os.path.isfile(os.path.join(VS_INSTALLER, "vswhere.exe")):
        raise SystemExit(f"vswhere.exe not found in {VS_INSTALLER}. Install Visual Studio 2022 Build Tools "
                         "with 'Desktop development with C++' (Native AOT needs its linker).")
    env["PATH"] = VS_INSTALLER + os.pathsep + env.get("PATH", "")
    for name in ("publish-win-x64", "publish-launcher", "publish-linux-x64"):
        shutil.rmtree(out_dir(name), ignore_errors=True)
    common = ["-c", "Release", "-p:DebugType=none", "-p:RestoreLockedMode=true"]
    single_file = ["--self-contained", "-p:PublishSingleFile=true", "-p:IncludeNativeLibrariesForSelfExtract=true",
                   "-p:EnableCompressionInSingleFile=true"]
    app = "src/ShipExport.App/ShipExport.App.csproj"
    run(["dotnet", "publish", app, "-r", "win-x64", *common, *single_file, "-o", out_dir("publish-win-x64")], env)
    run(["dotnet", "publish", "src/ShipExport.Launcher/ShipExport.Launcher.csproj", "-r", "win-x64", *common,
         "-o", out_dir("publish-launcher")], env)
    run(["dotnet", "publish", app, "-r", "linux-x64", *common, *single_file, "-o", out_dir("publish-linux-x64")], env)


def make_page() -> str:
    """README.html, which Help, Read Me opens: README.md as one page with its picture."""
    path = out_dir("README.html")
    os.makedirs(out_dir(), exist_ok=True)
    try:
        made = readme_html.page(Path(ROOT, "README.md"), REPO, prop("Version"))
    except readme_html.Stop as e:
        raise SystemExit(f"README.md: {e}")
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        f.write(made)
    return path


def doc_files() -> list[tuple[str, str]]:
    return [(out_dir("README.html"), "README.html"), *[(os.path.join(ROOT, *d.split("/")), d) for d in DOCS]]


def linux_files() -> list[tuple[str, str, int]]:
    """What the Linux package holds beside the program and the documents."""
    packaging = os.path.join(ROOT, "packaging", "linux")
    icons = os.path.join(packaging, "icons", "hicolor")
    return [(os.path.join(packaging, "install.sh"), "install.sh", 0o755),
            (os.path.join(packaging, COMMAND + ".desktop"), COMMAND + ".desktop", 0o644),
            *[(os.path.join(icons, size, "apps", COMMAND + ".png"), f"icons/hicolor/{size}/apps/{COMMAND}.png", 0o644)
              for size in sorted(os.listdir(icons))]]


def require(files: list[tuple]) -> None:
    for entry in files:
        if not os.path.isfile(entry[0]):
            raise SystemExit(f"missing: {entry[0]} (build first: run without --no-build)")


def check_pair(folder: str, version: str) -> None:
    """The helper must find the program next to it, wait for it, and pass its text and exit codes back."""
    helper = os.path.join(folder, COMMAND + ".com")
    r = subprocess.run([helper, "--version"], capture_output=True, text=True)
    if r.returncode != 0 or r.stdout.strip() != f"{COMMAND} {version}":
        raise SystemExit(f"{helper} --version gave {r.stdout.strip()!r} (exit {r.returncode}).")
    r = subprocess.run([helper, "--no-such-option"], capture_output=True, text=True)
    if r.returncode != 2 or f"{COMMAND}:" not in r.stderr:
        raise SystemExit(f"{helper} --no-such-option returned {r.returncode}, expected 2 with an error line.")
    r = subprocess.run([helper, "list", "none-\u2190\u017b.sfs"], capture_output=True)
    if "none-\u2190\u017b.sfs".encode() not in r.stderr:
        raise SystemExit(f"{helper} doesn't write its errors as UTF-8 when they go to a file or a program: {r.stderr!r}")
    print(f"checked: the helper prints {COMMAND} {version}, a bad option returns 2, and errors keep their letters")


def make_zip(out: str, files: list[tuple[str, str]]) -> str:
    """A .zip with each file at its name, with no folder around them: Explorer's "Extract All" already makes one."""
    require(files)
    with zipfile.ZipFile(out, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as z:
        for src, name in files:
            z.write(src, name)
    return out


def make_tar(out: str, folder: str, files: list[tuple[str, str, int]]) -> str:
    """A .tar.gz of one folder. The modes are set here (Windows has none), and the owner is root (0/0)."""
    require(files)
    now = int(time.time())
    with tarfile.open(out, "w:gz", compresslevel=9) as t:
        made = set()

        def add_dir(path: str) -> None:
            if not path or path in made:
                return
            add_dir(path.rpartition("/")[0])
            d = tarfile.TarInfo(path)
            d.type, d.mode, d.mtime = tarfile.DIRTYPE, 0o755, now
            t.addfile(d)
            made.add(path)

        for src, name, mode in files:
            full = f"{folder}/{name}"
            add_dir(full.rpartition("/")[0])
            with open(src, "rb") as f:
                data = f.read()
            if name.endswith((".sh", ".desktop", ".md", ".txt", "LICENSE", "NOTICE")):
                data = data.replace(b"\r\n", b"\n")  # a script with Windows line endings won't run
            info = tarfile.TarInfo(full)
            info.size, info.mode, info.mtime = len(data), mode, now
            t.addfile(info, io.BytesIO(data))
    return out


def make_source(out: str, folder: str) -> str:
    """The source as it is in the last commit. Changes that aren't committed stop it: the source must be the program's."""
    changed = subprocess.run(["git", "status", "--porcelain"], cwd=ROOT, capture_output=True, text=True, check=True).stdout
    if changed:
        raise SystemExit(f"commit first: the source zip comes from the last commit, and these files differ from it:\n{changed}")
    subprocess.run(["git", "archive", "--format=zip", f"--prefix={folder}/", "-o", out, "HEAD", "--", ".",
                    *[f":(exclude){n}" for n in NOT_SOURCE]], cwd=ROOT, check=True)
    return out


def sha256(path: str) -> str:
    with open(path, "rb") as f:
        return hashlib.file_digest(f, "sha256").hexdigest()


def write_sums(path: str, outputs: list[str]) -> str:
    """The sha256sum format (hash, two spaces, name; LF), so `sha256sum -c <file>` works."""
    with open(path, "w", encoding="ascii", newline="\n") as f:
        for o in outputs:
            f.write(f"{sha256(o)}  {os.path.basename(o)}\n")
    return path


def main(args: list[str]) -> int:
    if args not in ([], ["--no-build"]):
        print("usage: make_beta_zip.py [--no-build]   (the version comes from Directory.Build.props)")
        return 2
    version = prop("Version")
    base = f"{prop('Product').replace(' ', '')}-{version}"
    # First, so that a change that isn't committed stops the run before the long build.
    os.makedirs(out_dir(), exist_ok=True)
    source = make_source(out_dir(base + "-source.zip"), base + "-source")
    make_page()
    if not args:
        build()

    windows = [(out_dir("publish-win-x64", COMMAND + ".exe"), COMMAND + ".exe"),
               (out_dir("publish-launcher", "ShipExport.Launcher.exe"), COMMAND + ".com"),
               *doc_files()]
    require(windows)
    stage = out_dir(base + "-win-x64")
    shutil.rmtree(stage, ignore_errors=True)
    os.makedirs(stage)
    for src, name in windows[:2]:
        shutil.copy2(src, os.path.join(stage, name))
    check_pair(stage, version)
    zipped = make_zip(out_dir(base + "-win-x64.zip"), windows)

    linux = [(out_dir("publish-linux-x64", COMMAND), COMMAND, 0o755), *linux_files(),
             *[(src, name, 0o644) for src, name in doc_files()]]
    tarred = make_tar(out_dir(base + "-linux-x64.tar.gz"), base + "-linux-x64", linux)

    sums = write_sums(out_dir(base + "-SHA256SUMS"), [zipped, tarred, source])
    for o in (zipped, tarred, source, sums):
        print(f"wrote {o} ({os.path.getsize(o):,} bytes)")
    print(f"RESULT: BUILT {base} for Windows and Linux, with its source")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
