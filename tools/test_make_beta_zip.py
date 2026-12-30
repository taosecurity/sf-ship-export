"""Tests for make_beta_zip.py. Run: python -I tools/test_make_beta_zip.py (no build and no game files needed)."""
import json
import os
import re
import sys
import tarfile
import tempfile
import unittest
import zipfile

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import make_beta_zip as pack  # noqa: E402

# Build tools, and files for systems that have no package.
NOT_IN_THE_PROGRAM = {"Avalonia.BuildServices", "Microsoft.NET.ILLink.Tasks", "HarfBuzzSharp.NativeAssets.macOS",
                      "HarfBuzzSharp.NativeAssets.WebAssembly", "SkiaSharp.NativeAssets.macOS",
                      "SkiaSharp.NativeAssets.WebAssembly"}


class PackageTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory(prefix="pack test ")
        self.addCleanup(self.temp.cleanup)
        self.script = self.file("in/install.sh", b"#!/bin/sh\r\necho hello\r\n")
        self.program = self.file("in/program", b"MZ\r\n\x00")

    def file(self, name: str, data: bytes) -> str:
        path = os.path.join(self.temp.name, *name.split("/"))
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, "wb") as f:
            f.write(data)
        return path

    def test_the_tar_marks_programs_and_keeps_scripts_runnable(self):
        out = pack.make_tar(os.path.join(self.temp.name, "a.tar.gz"), "top", [
            (self.program, "program", 0o755), (self.script, "install.sh", 0o755), (self.script, "d/e/NOTICE", 0o644)])
        with tarfile.open(out) as t:
            modes = {m.name: m.mode for m in t.getmembers()}
            self.assertEqual(modes, {"top": 0o755, "top/program": 0o755, "top/install.sh": 0o755, "top/d": 0o755,
                                     "top/d/e": 0o755, "top/d/e/NOTICE": 0o644})
            self.assertEqual(t.extractfile("top/install.sh").read(), b"#!/bin/sh\necho hello\n")
            self.assertEqual(t.extractfile("top/program").read(), b"MZ\r\n\x00")

    def test_the_zip_has_no_folder_around_its_files(self):
        out = pack.make_zip(os.path.join(self.temp.name, "a.zip"), [(self.program, "p.exe"), (self.script, "d/NOTICE")])
        with zipfile.ZipFile(out) as z:
            self.assertEqual(z.namelist(), ["p.exe", "d/NOTICE"])

    def test_the_linux_package_has_the_icon_that_the_menu_entry_names(self):
        files = {name: src for src, name, _ in pack.linux_files()}
        with open(files["sf-ship-export.desktop"], encoding="utf-8") as f:
            icon = re.search("^Icon=(.+)$", f.read(), re.M).group(1)
        for size in (16, 48, 256):
            with open(files[f"icons/hicolor/{size}x{size}/apps/{icon}.png"], "rb") as f:
                head = f.read(24)
            self.assertEqual((head[:4], int.from_bytes(head[16:20], "big")), (b"\x89PNG", size))

    def test_a_missing_file_is_named(self):
        gone = os.path.join(self.temp.name, "gone.exe")
        with self.assertRaises(SystemExit) as e:
            pack.make_zip(os.path.join(self.temp.name, "a.zip"), [(gone, "gone.exe")])
        self.assertIn(gone, str(e.exception))

    def test_the_checksum_file_is_in_the_sha256sum_format(self):
        path = pack.write_sums(os.path.join(self.temp.name, "SHA256SUMS"), [self.file("abc.zip", b"abc")])
        with open(path, "rb") as f:
            self.assertEqual(f.read(),
                             b"ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad  abc.zip\n")

    def test_the_source_zip_can_be_built_and_has_none_of_our_notes(self):
        listed = pack.subprocess.run(["git", "ls-files", "--", ".", *[f":(exclude){n}" for n in pack.NOT_SOURCE]],
                                     cwd=pack.ROOT, capture_output=True, text=True, check=True).stdout.split("\n")
        for needed in ("ShipExport.slnx", "global.json", "LICENSE", "src/ShipExport.App/Program.cs",
                       "tools/make_beta_zip.py", "vendor/sf-mod-check.files.json"):
            self.assertIn(needed, listed)
        self.assertEqual([n for n in listed if n.split("/")[0] in ("NOTES.md", "AUDIT.md", "PLAN.md", "ideas", "proof", "testplan", "work") or n in ("tools/compare_pictures.py", "CHANGELOG-private-builds.md")], [])

    def test_every_file_the_readme_links_to_is_packaged(self):
        with open(os.path.join(pack.ROOT, "README.md"), encoding="utf-8") as f:
            linked = {t for t in re.findall(r"\]\(([^)#]+)\)", f.read()) if "://" not in t}
        self.assertTrue(linked)
        self.assertEqual(linked - set(pack.DOCS), set())
        with open(os.path.join(pack.ROOT, "packaging", "linux", "install.sh"), encoding="utf-8") as f:
            script = f.read()
        installed = {n: set(re.search(rf'^{n}="([^"]*)"', script, re.M)[1].split()) for n in ("DOCS", "DOC_FOLDERS")}
        self.assertEqual(linked - installed["DOCS"] - {"docs/window.png"}, set())   # the page holds the picture itself
        self.assertEqual({d.split("/")[0] for d in pack.DOCS if d.startswith(("licenses/", "vendor/"))}, installed["DOC_FOLDERS"])
        pack.make_page()
        pack.require(pack.doc_files())
        self.assertIn("README.html", [name for _, name in pack.doc_files()])

    def test_every_library_in_the_program_is_named_in_the_notice(self):
        with open(os.path.join(pack.ROOT, "src", "ShipExport.App", "packages.lock.json"), encoding="utf-8-sig") as f:
            targets = json.load(f)["dependencies"].values()
        packages = {name for t in targets for name, d in t.items() if d["type"] != "Project"}
        with open(os.path.join(pack.ROOT, "NOTICE"), encoding="utf-8") as f:
            words = set(re.split(r"[\s,;:()]+", f.read()))
        self.assertEqual(sorted(packages - words - NOT_IN_THE_PROGRAM), [])

    def test_every_license_file_the_notice_names_is_packaged(self):
        with open(os.path.join(pack.ROOT, "NOTICE"), encoding="utf-8") as f:
            named = set(re.findall(r"licenses/[\w.-]+\.txt", f.read()))
        folder = os.path.join(pack.ROOT, "licenses")
        there = {"licenses/" + n for n in os.listdir(folder)} if os.path.isdir(folder) else set()
        self.assertTrue(named)
        self.assertEqual(named, there)
        self.assertEqual(named - set(pack.DOCS), set())


if __name__ == "__main__":
    unittest.main()
