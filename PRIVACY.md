# SF Ship Export: privacy

Effective 2026-12-28.

The program collects nothing and sends nothing. It makes no network connections. The links in **Help, Credits** and **Help, About** open in your
browser, and only when you click them.

## What it reads and writes

- **Reads:** the saves and ship files you open, and the game's plugins and archives. It never changes them.
- **Writes:** its settings, a log of each run, and a cache of ship pictures, in the folders `sf-ship-export paths` shows.
  Other files only when you ask: ship files, pictures, movies, text files with a ship's details, and mod projects, in the place you pick.
- **Its own libraries:** when it starts, a few of them are unpacked into `%TEMP%\.net\sf-ship-export` (Linux:
  `~/.net/sf-ship-export`).

## Your character's name

A save holds your character's name, and the save's file name can hold it too. The window and `list` show them to you. They
never go into a ship file, a picture, a movie, a text file with a ship's details, a plugin or a README. The log hides them. A ship's own name does go into those
files, and so does the author's name you type.

The output of `list --json` has character names and the paths of your saves, so look before you share it.

## Removing it

The steps are in the Read Me, under "Privacy and removal". They remove the program, its settings, its logs, the
kept pictures, and the `.net` folder above. Your ship files, pictures, movies, text files, and mod projects stay where you put them.
