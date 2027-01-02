# Changelog

## 0.1.5 (2027-01-02)

### What's new

**Highlight a part.** Click a part in the **Parts** tab. The ship turns gray, the part turns orange, and its statistics stand below it. **Export, The highlighted part's pictures** saves all seven sides.

**Save a ship's details as a text file.** **Export, The shown ship's details and parts (text file)** writes what the **Details** and **Parts** tabs show. Each part's line now ends with the plugin that the part comes from. The command `show` prints the same lines.

**Deck plans are easier to read.** A deck plan shows the inside of one deck from above, without its roof. Most furniture is now orange, and the rest is gray. Each deck fills its own picture.

**The window says when ships aren't listed.** The line at the bottom counts your ships that have no part list, and says how to see them.

### Fixes

- **Ships with more than 30 million triangles can be drawn.** The program said that such a ship has too many triangles to draw. A test ship with 129 million triangles took about 2 GB of memory. That test used 52 copies of one ship, so a ship with many different large models takes more.
- **Some parts were drawn the wrong way around.** A player saw a slab on the picture of a ship that has no such part. It was a part from a mod, drawn half a turn off. A few small objects of the game itself had the same fault.
- **Parts from a mod could count as grav drives.** Some mods give habs a little grav jump thrust. The program took such a hab for a second grav drive, and said that the ship can't jump. It now tells grav drives and reactors by the ship builder's own menu, as the game does.
- **Names no longer show `<ID=...>`.** Some mods put such a tag into the names of their parts.

Pictures say "Skill and crew bonuses not included" in place of "before skills and crew". The numbers mean the same. The first time you look at a ship after the update, its pictures are drawn again.

### Example

This example prints what the text file holds for the ship Grayfox. Three dots stand for lines that are left out here.

    > sf-ship-export show Grayfox.ship.json
    Grayfox
    Ship
      Class                  C
      Parts                  63
    ...
    Part list
        1 x 120LD Landing Bay  (Starfield.esm)
        1 x 200CM Ballast Shielded Cargo Hold  (Starfield.esm)
        1 x 28T Defender Shield Generator  (Starfield.esm)
    ...
    RESULT: OK, 63 parts

## 0.1.4 (2027-01-01)

### What's new

**Pictures, deck plans, and movies now say what made them.** Two orange lines at the bottom name the program and its address:

    Made with SF Ship Export by Richard Bejtlich (taosecurity)
    https://github.com/taosecurity/sf-ship-export

Files that you saved before stay as they are. To get the lines on them, save them again into another folder.

### Example

This example draws a ship from seven sides, with a sheet, on black and on white. It also lists the 16 files, which are left out here.

    > sf-ship-export draw Grayfox.ship.json --out Pictures
    RESULT: OK, 16 picture(s); Length 49.5 m   width 42.1 m   height 11.6 m

## 0.1.3 (2026-12-29)

### Fixes

**The list of your ships could be wrong.** A save has two lists of the player's ships, and they can differ. SF Ship Export went by the one that a quest keeps. It now goes by the game's own list, the one that the game's View Ships menu shows.

- **A ship that you own could be missing.** If you had changed it in the ship builder, it was only under **Ships of others too**, marked "(not owned)". A ship file of such a ship says that its designer is unknown. Move that file away, and export the ship again. If a mod project already has the ship, type your name under "designed by". For Nexus Mods or Creations, check "I have their permission" too.
- **A ship that you no longer have could show as yours.** Examples are the prototype ship of the quest "The Best There Is", and a home ship that you had before. If you open an older save too, a ship that you had then still shows as yours.
- **A save whose list can't be read** still shows every ship that has a part list as yours, with a message. Its ship files now say that the designer is unknown, because the program can't tell.

### Example

This example lists the ships in a made-up save. The quest's list doesn't have the second ship, so 0.1.2 left it out.

    > sf-ship-export list Saves
    FF000812  Star Runner  (Quill Farrow)  9 parts  2024-09-05 21:56  1 save(s), 1 layout(s)
    FF000813  Star Runner  (Quill Farrow)  8 parts  2024-09-05 21:56  1 save(s), 1 layout(s)
    RESULT: OK, 2 ship(s) from 1 save(s) and 0 ship file(s), 2 can be exported; 1 ship(s) of others not listed (--others)

## 0.1.2 (2026-12-28)

### What's new

This is the first release. SF Ship Export takes the ships you built in Starfield out of your saves, on Windows and Linux. It never changes a save or the game. It is an early version, and nobody has tried it on a real Linux PC with the game yet.

### Example

This example lists the ships in three made-up saves of one character.

    > sf-ship-export list Saves
    FF000812  Second Wind  (Quill Farrow)  9 parts  2026-12-24 19:05  1 save(s), 1 layout(s)
    FF000812  Star Runner  (Quill Farrow)  9 parts  2026-12-24 18:40  2 save(s), 2 layout(s)
    RESULT: OK, 2 ship(s) from 3 save(s) and 0 ship file(s), 2 can be exported; 1 ship(s) of others not listed (--others)

### What it does

- **It lists your ships.** Open your save folder, some saves, or ship files. A ship that is in many saves is one line, as long as its name stays the same.
- **It draws them.** Each ship gets seven views, a sheet with all of them, and a movie of the ship turning. Most ships get deck plans too.
- **It saves the pictures for a screen and for a printer.** Every picture and deck plan is saved on black and on white.
- **It shows the details.** You see the ship's statistics, its parts, and the mods that those parts need.
- **It writes ship files.** One small file holds one ship, so you can keep it or share it.
- **It builds a mod that sells your ships.** The mod can be for yourself, for Nexus Mods, or for Creations. Keep the project folder, because every update needs it. Players keep the ships they own unless you remove a ship from the mod.
- **It works in a terminal too.** Commands list, show, export, and draw ships, save movies, and build mods.

### Not yet

- **Saves from the Game Pass version can't be opened.** They are in another format.
- **Objects that you placed inside a ship aren't in the mod.** The ship gets its parts' normal interiors.
- **Price and missile damage aren't shown.** The README lists the other limits.

### Thanks

This program could not exist without Richard's Public Modding Tools. You can find them at <https://taosecurity.github.io/#tools>.
