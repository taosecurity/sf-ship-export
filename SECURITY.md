# Security

## What the program promises

- **It only reads your saves and the game.** It refuses to write into the game's Data folder.
- **No network.** It sends and downloads nothing, and has no self-update.
- **Files from other people:** a damaged or hostile save, ship file or model stops with a message. Nothing in one is run.
- **Names in files aren't paths.** A project can name only ship files in its own `ships` folder.
- **Text from files is cleaned** before it goes to the terminal or the log, so a name can't send control codes.
- **It starts other programs only when you ask for something that needs them.** They are SF Content Explorer, from the
  path you picked in Settings, your system's file manager, and on Linux the `ffmpeg` on your `PATH` for a movie.
  The **Help** menu opens a web link in your browser, README.html, the log, or the settings folder when you click a link or line for it. On
  Windows, the terminal helper starts the program beside it.

## Reporting a problem

Report a security problem privately, through the repo's [Report a
vulnerability](https://github.com/taosecurity/sf-ship-export/security/advisories/new) page. Report any other problem on
the [Issues page](https://github.com/taosecurity/sf-ship-export/issues). Give the version (`sf-ship-export --version`) and
attach the log of the run that went wrong. Its name holds the date and time when that run started. Look through the log
first. Don't attach a save, because it holds your character's name.

Only the newest version gets fixes.
