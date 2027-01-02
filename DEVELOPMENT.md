# Building and changing SF Ship Export

C# on .NET 10 with [Avalonia](https://avaloniaui.net/) for the window, so one code base runs on Windows and Linux.

## What you need

- The .NET SDK version that `global.json` names (10.0.405).
- Python 3.11 or later, for the scripts in `tools/`.
- On Linux, for the window tests: `fontconfig` and a font such as `fonts-dejavu-core`. For the movie tests: `ffmpeg`.
  Without it the tests write no movie file, and check the message instead.

## Layout

| Folder | What it holds |
|---|---|
| `src/ShipExport.Core` | Everything that isn't the window: saves, ship files, details, drawing, mod projects, settings, logging and the commands. |
| `src/ShipExport.App` | The window (exe `sf-ship-export`). The colors that every part shares are in `App.axaml`, and the colors by area are in `Tints.cs`. |
| `src/ShipExport.Launcher` | The small terminal helper for Windows, `sf-ship-export.com`. |
| `src/*.Snapshot` | Build the copies in `vendor/`. |
| `vendor` | Copies of sf-save-reader and sf-mod-check. Never edit them here: fix the tool itself, then run `tools/update_snapshot.py`. A test compares each file with the list beside its folder. |
| `licenses` | The license texts of the libraries and of the pictures' font. |
| `tests` | Tests with made-up saves, plugins, ships and models. They need no game files and no screen. |

## Build and test

```
dotnet test ShipExport.slnx
dotnet run --project src/ShipExport.App -- --version
```

Warnings are errors, and packages are pinned with lock files (`packages.lock.json`). After a change of the SDK or of a
package, run `dotnet restore ShipExport.slnx --force-evaluate` and commit the lock files.

On a Windows PC with WSL, `tools/wsl_test.sh` copies the source into WSL and runs the tests there. CI
(`.github/workflows/ci.yml`) runs them on Windows and Ubuntu.

## Making the packages

On Windows, with Visual Studio 2022 Build Tools ("Desktop development with C++", for the terminal helper):

```
python -I tools/test_readme_html.py
python -I tools/test_make_beta_zip.py
python -I tools/make_beta_zip.py
```

The last command puts the Windows zip, the Linux `.tar.gz`, the source zip and their checksum file in `dist/`. Commit
first: the source comes from the last commit. After you add or remove
a package, update `NOTICE` and `licenses/`: the second command fails when a package isn't named there.
`python -I tools/make_icon.py` (needs Pillow) draws the icon files again.

## Rules the code keeps

- It never writes to a save or to the game's Data folder.
- A character's name and a save's name never go into a ship file, picture, movie, text file with a ship's details, plugin, README or log.
- An update keeps every ship's record numbers. A build drops a ship only when the person says so, and then no other ship ever gets that ship's numbers.
- One file writes a movie's bytes, with Windows' own encoder or the installed `ffmpeg` on Linux: `src/ShipExport.Core/Drawing/MovieFile.cs`.
- One file calls the ship builder of the BuildKit package: `src/ShipExport.Core/Build/Builder.cs`.
