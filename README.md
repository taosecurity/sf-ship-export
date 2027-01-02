# SF Ship Export

SF Ship Export takes the ships you built in Starfield out of your saves. It lists them, shows their details, and draws
them as pictures and as a movie. It writes each ship as a small ship file. It also builds a mod that sells your ships to
you in the game. The mod can be for yourself, for Nexus Mods, or for Creations. The program never changes a save or the
game, and it uses no network.

![The window in its dark colors. On the left is the list of ships. On the right is a picture of the ship Grayfox with its statistics, and a row of small pictures below it.](docs/window.png)

The picture shows Grayfox, a ship that Richard built, in the **Renders** tab.

This program could not exist without [Richard's Public Modding Tools](https://taosecurity.github.io/#tools). They check,
build, and test Starfield mods, and anyone can use them.

This is an unofficial tool. Bethesda didn't make or approve it.

This is version 0.1.5 for Windows x64 and Linux x64. Download the package for your system from the [Releases
page](https://github.com/taosecurity/sf-ship-export/releases), unpack it into a folder of its own, and start it. You
don't need a terminal.

| System | Package | What to start |
|---|---|---|
| Windows | `SFShipExport-<version>-win-x64.zip` | Double-click `sf-ship-export.exe`. |
| Linux | `SFShipExport-<version>-linux-x64.tar.gz` | Run `./sf-ship-export` in the folder that it unpacks to. |

AI assistants find step-by-step instructions in [AGENTS.md](AGENTS.md).

## Example

This example lists the ships in three made-up saves of one character.

```
> sf-ship-export list Saves
FF000812  Second Wind  (Quill Farrow)  9 parts  2026-12-24 19:05  1 save(s), 1 layout(s)
FF000812  Star Runner  (Quill Farrow)  9 parts  2026-12-24 18:40  2 save(s), 2 layout(s)
RESULT: OK, 2 ship(s) from 3 save(s) and 0 ship file(s), 2 can be exported; 1 ship(s) of others not listed (--others)
```

`FF000812` is the ship's number in the save. Both lines have the same one, because the ship got a new name in the last
save. A layout is one design of a ship. The window shows the same list, with details, pictures, and deck plans beside
it.

## Install

Each system has its own steps, and the last item is for both.

- **On Windows, unzip and double-click.** Unzip the download into a new folder and double-click `sf-ship-export.exe`.
  Windows may show "Windows protected your PC", because the program isn't signed. Choose **More info**, then **Run
  anyway**. Keep both `sf-ship-export` files and `README.html` in one folder. The small helper, `sf-ship-export.com`, is
  for the terminal.
- **On Linux, unpack and run.** Unpack the `.tar.gz` and run `./sf-ship-export`. If you want the program in your app
  menu, run `./install.sh`, which copies it to `~/.local/bin` and adds this Read Me with its documents, and the menu
  entry with its icon. `./install.sh --uninstall` takes all of it out again.
- **To build a mod, get Ship Vendor Framework.** The vendors of [that
  mod](https://www.nexusmods.com/starfield/mods/10057) sell the ships. Everyone who uses your mod needs it too.

Each download carries its own .NET runtime, so Windows needs nothing else, except for the movie on an N edition. On
Linux the window uses system libraries such as fontconfig and X11, which most desktops have. If one is missing, the
program names it and the package to install.

### Where your game is

The program looks for the game's Data folder in the usual Steam places. If yours is somewhere else, choose
**Settings, The game's Data folder**, or give `--data` in a terminal.

If you use Mod Organizer 2, start the program from inside it, as you do with other tools. Mod Organizer 2 keeps your mods
outside the Data folder. Without that step, parts from your mods show as not installed.

## Using the window

These steps take you from a save to pictures, ship files, or a mod.

1. **Open your saves.** In the **File** menu, open your own save folder, some saves, a folder, or ship files.
2. **Click a ship in the list.** The newest one shows by itself. A ship that is in many saves is one line, as long as
   its name stays the same. If you changed a ship over time, choose an older layout above the pictures.
3. **Look at it.** **Renders** has pictures from seven sides, a sheet with all of them, and a movie of the turning ship.
   The other tabs have deck plans, details, and parts. The first ship takes some seconds.
4. **Check the ships you want.** Write them as ship files with the **Export** menu, or build a mod with the **Mod**
   menu.
5. **Save the pictures.** **Export, The shown ship's renders (pictures)** saves the pictures of the ship that you see,
   not of the checked ones. The movie is saved the same way. So are the deck plans, once you have opened the **Deck
   plans** tab.
6. **Highlight a part.** Click a part in the **Parts** tab. The ship turns gray, the part turns orange, and its
   statistics stand below it. Where something hides the part, a darker orange shows through. **Export, The highlighted part's
   pictures** saves all seven sides.
7. **Save the details.** **Export, The shown ship's details and parts (text file)** writes what those two tabs show as one
   text file.

A deck plan shows the inside of one deck from above, without its roof. Most furniture is orange, and the rest is gray.

Each picture and deck plan is saved twice. One is on black, and one is on white for a printer. The white one's name ends
in `-white`.

If a ship is missing, choose **All my ships** above the list. The line at the bottom of the window says how many of your
ships can't be exported. A ship that shows "no part list" there can't be exported,
and its name usually shows as "(no name)". The save holds a list of parts for a ship that you changed in the ship
builder. Change something there, save, and open the new save.

The window is dark at the first start. **View, Dark theme** changes that. **View, Fonts and spacing** changes the letters
and the rows.

The movie is an MP4 file of 20 seconds, 1920 by 1080 pixels, without sound. Saving one takes about a minute for a large
ship, and can take more than ten minutes for a ship with over 100 million triangles. Windows writes it with its own encoder, and an N edition of Windows needs the Media Feature Pack for that. On Linux
it needs `ffmpeg`, from your package manager.

## Building a mod

Check the ships and choose **Mod, New mod from the checked ships**. The window asks who the mod is for, its name, its
author, its version, and a description. It also asks for these four.

| Field | What it is |
|---|---|
| Plugin | The mod's file in the game. The program suggests one from the mod's name. It starts with a letter, holds letters, digits, `-`, and `_`, and ends in `.esm`. |
| Record prefix | 2 to 12 letters and digits, starting with a letter, such as your initials and the mod's. The name of everything that the mod adds starts with it, so that other modders can tell whose it is. Players don't see it. |
| Sold at | The place of the vendor who sells the ships. |
| Project folder | Where the program keeps the mod. It suggests one in your Documents folder. |

What you get depends on who the mod is for.

| The mod is for | What you get more |
|---|---|
| For me | Nothing more. |
| Nexus Mods | A question about permission for ships that someone else designed. |
| Creations | The same question, and a text with the description and the upload steps. You upload with the Creation Kit. |

**Build mod** makes a plugin, a zip, and a README, and checks them with sf-mod-check. They are in the project folder, in
`builds` and a folder with the version's number, and **Show the files** opens it. Install the zip with a mod manager such
as Vortex or Mod Organizer 2, and enable the plugin. Then go to the vendor under **Sold at** and buy the ship. In a game
that is already running, it can take up to 7 days of game time until the vendor has your ships.

Know these things before you share a mod.

- **Try each ship yourself.** Buy, board, and fly it before you publish the mod, and keep a save from before you install
  it. A ship from the same ship builder was bought, flown, docked, landed, saved, and loaded again in the game. The
  ladder worked, and the crew walked around inside. Not every ship has been tried.
- **Keep the project folder.** Every update needs it, because it holds the ships' record numbers. Players keep the ships
  they own only when those numbers stay the same. No other ship ever gets a ship's numbers.
- **An update can add, change, or remove ships.** When you take a ship out, the program asks first, because players who
  own it lose it.
- **Parts from other mods make those mods required.** The program lists them.
- **Equipment modules come with the ship.** A buyer gets the modules, but not their schematics.
- **Ask before you publish someone else's ship.** Publish it only with its designer's permission.
- **Removing such a mod costs you the ship.** Before you remove it, make another ship your home ship, empty the bought
  one, sell it, and save. The mod's README says so too.

## In a terminal

Open the program's folder in File Explorer, type `powershell` into the address bar, and press Enter. The first line below
names the game's usual save folder, and it is needed again in each new PowerShell window. If your Documents folder is
somewhere else, for example in OneDrive, change it. Put your ship's name in place of `Star Runner`. The new folders
`MyShips`, `Pictures`, `Plans`, and `Movies` are made in the program's folder, so move them before you delete that one.

```
$saves = "$HOME\Documents\My Games\Starfield\Saves"
.\sf-ship-export list $saves
.\sf-ship-export show $saves --ship "Star Runner"
.\sf-ship-export export $saves --out MyShips
.\sf-ship-export draw $saves --ship "Star Runner" --out Pictures
.\sf-ship-export draw $saves --ship "Star Runner" --decks --out Plans
.\sf-ship-export movie $saves --ship "Star Runner" --out Movies
.\sf-ship-export --help
```

`.\sf-ship-export build` and a mod's project folder build that mod again. The window makes the project. On Linux, type
`./sf-ship-export` instead.

`sf-ship-export commands --json` prints the commands in the PMT format, for programs that make menus from it. SF Content
Explorer can't add this program to its **Tools** menu on Windows yet.

## What it can't do yet

These are the limits of this version.

- **The Linux version is new.** Its tests pass on Linux, but nobody has tried it on a real Linux PC with the game yet.
- **Older saves can't be read.** It needs saves from game version 1.16.236 on. Load an older save in the current game
  and save again.
- **Game Pass and Xbox saves can't be opened.** Game Pass keeps its saves in another format, and saves on a console
  can't be reached. If you also play on Steam, the saves from there work.
- **The pictures have no textures or decals.** They are drawings from the game's models, with shapes and the main paint
  color. For a mod page, take your own screenshots in the game.
- **There is no view from inside a ship yet.** The deck plans show each deck from above.
- **Objects that you placed inside a ship aren't in the mod.** The ship gets its parts' normal interiors.
- **The numbers in Details leave out skills, crew, and power settings.** They include the effects of equipment modules.
  The landing check was compared with the game's ship builder for only one ship.
- **Price and missile damage aren't shown.** The program doesn't know them.
- **Some deck plans can't be drawn.** A ship with a custom interior from a mod may show no deck.

## Privacy and removal

The program only reads your saves and the game, and it sends nothing. A link opens in your browser, and only when you
click it. See [PRIVACY.md](PRIVACY.md) and [SECURITY.md](SECURITY.md).

These steps remove the program. Your ship files, pictures, movies, text files, and mod projects stay where you put them.

1. Run `.\sf-ship-export paths` in the program's folder. On Linux, run `./sf-ship-export paths`. It shows where the
   settings, the logs, and the kept pictures are.
2. If you ran `./install.sh` on Linux, run `./install.sh --uninstall` in the program's folder.
3. Delete the program's folder.
4. Delete the folder of the settings file, which holds the logs too, and the folder of the kept pictures.
5. Delete `%TEMP%\.net\sf-ship-export`, or `~/.net/sf-ship-export` on Linux. The program unpacks a few of its libraries
   there when it starts.

## Words used here

| Word | Meaning |
|---|---|
| Ship file | A small file with one ship's design, which ends in `.ship.json`. |
| Layout | One design of a ship. A ship that you changed over time has several. |
| Part list | The list of a ship's parts in a save. A ship gets one when you change it in the ship builder. |
| Plugin | A mod's data file, which adds things to the game. |
| Record number | The number by which the game knows a thing in a plugin, such as a ship. |
| Project folder | The folder where the program keeps a mod that you build. |
| Vendor | The person in the game who sells the ships of your mod. |

## If something goes wrong

Every run writes a log. **Help, Open the log file** opens the one of this run, and the command `paths` shows the folder.
The log hides character names and the names of saves, but look at it before you share it.

## Building from source

See [DEVELOPMENT.md](DEVELOPMENT.md). Changes are in [CHANGELOG.md](CHANGELOG.md).

## Found a mistake?

Report it on the [Issues page](https://github.com/taosecurity/sf-ship-export/issues), and attach the log of the
run that went wrong. Its name holds the date and time when that run started. Look through the log first. Don't attach a
save, because it holds your character's name. An exported ship file is enough. Report a security problem privately, as
[SECURITY.md](SECURITY.md) says.

## Our own work, and credits

**Reading and writing ships is our own work.** We wrote the code that reads ships from saves, writes ship files, builds
the mods, and draws the pictures and deck plans. We proved how a save stores a ship by studying the game itself and our
own saves. The [format document](https://github.com/taosecurity/sf-save-reader/blob/main/FORMAT.md) of sf-save-reader
shows the evidence. SF Ship Export holds no code from another ship tool. Richard Bejtlich develops the program, and
Claude programs it.

**Our Public Modding Tools made this program possible.** It could not exist without these four, which are free and open
source. The [list](https://taosecurity.github.io/#tools) has all of our tools.

- **[sf-save-reader](https://github.com/taosecurity/sf-save-reader) reads the saves.** It also writes the ship files.
- **[BuildKit](https://github.com/taosecurity/BuildKit) builds the mods.** It turns ship files into a plugin.
- **[sf-mod-check](https://github.com/taosecurity/sf-mod-check) checks each mod.** It also reads the game's archives.
- **[sf-pex-tools](https://github.com/taosecurity/sf-pex-tools) showed how to draw the models.** We rewrote its drawing
  in C# for this program.

**Thank you to the people whose work we build on.** [NOTICE](NOTICE) lists every library and its license.

- **[Mutagen](https://github.com/Mutagen-Modding/Mutagen) reads and writes plugins.** Noggog and the Mutagen team make
  it.
- **[Ship Vendor Framework](https://www.nexusmods.com/starfield/mods/10057) sells the ships in the game.** rux616 makes
  it, and every mod built here needs it.
- **[StarfieldSaveTool](https://github.com/Nexus-Mods/StarfieldSaveTool) documented the outer layer of a save.**
  insomnious makes it. sf-save-reader builds on it and on the public work of UESP, CommonLibSF, and xEdit.
- **[Avalonia](https://avaloniaui.net/) draws the window.** The pictures use SkiaSharp and the font Chakra Petch.

**Two other tools move ships in other ways.** They are separate projects, and you may prefer one of them.

- **[Starfield Ship Transfer](https://www.nexusmods.com/starfield/mods/18534) copies a ship from one save into another.**
  MAXst191 makes it.
- **[Transfer Spaceships Across Universes](https://www.nexusmods.com/starfield/mods/13449) works inside the game.**
  LarannKiar makes it, and it exports and imports ships.

## License

The license is GPL-3.0. See [LICENSE](LICENSE) and [NOTICE](NOTICE). The source code is at
<https://github.com/taosecurity/sf-ship-export>. Starfield is a trademark of Bethesda. This program isn't theirs, and it
holds none of their files.
