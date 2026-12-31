# RoCs-PC Fixer

Goes through a [RoCs-PC](https://github.com/ReignOfComputer/RoCs-PC) collection, finds every Pokémon PKHeX calls illegal, makes it legal where that's possible, and lists what the others need. It's a program of its own: ShinyForge doesn't have to be installed.

## Use it

1. Unzip RoCs-PC somewhere, for example on the desktop.
2. Download **RoCs-PC-Fixer.exe** from the [Releases page](https://github.com/Domsanna/ShinyForge/releases/latest) and double-click it. It isn't code-signed yet, so Windows may warn you: click **More info**, then **Run anyway**.

   It looks for the folder by itself (next to the program, Desktop, Downloads, Documents, the top of each drive). If it can't find it, drag the folder into the window.
3. Choose **F** (fix), **C** (check only, nothing in the collection changes) or **U** (undo, when there's a backup).

It takes a few minutes. Next to the collection you then have:

| | |
|---|---|
| `Backup of originals <date>.zip` | The untouched original of every file it replaced |
| `Report of all changes <date>.csv` | What was wrong with each Pokémon, and what was changed |
| `Illegal\Tracker` | Legal, except that they need a real Pokémon HOME tracker |
| `Illegal\Unfixed` | Can't be fixed automatically |
| `Illegal\What each Pokemon needs.txt` | What each of those needs |

When the collection isn't inside a folder with "RoCs" in its name, these go in a folder called `RoCs-PC Fixer results`.

## What it changes

- **Repairs** keep the PID, IVs and trainer. Most of these Pokémon were damaged by an old transfer tool: wrong PP, a wrong dash in Japanese names, missing transfer or contest data.
- **New PID/IVs**, only if you say yes: some Pokémon have a PID and IVs that can't exist together. They're made again from the real encounter with the same species, trainer, nature and shininess. The shiny Odd Eggs get the stats real ones have.
- **HOME trackers are never made up.** Only HOME can give a real one.

Every new file is checked again before it's written. A file that changed while the fixer was running is left alone. Legal means it passes PKHeX's checks, not that it's proven genuine.

**Undo** puts back the originals of the last run. If that run carried on from one that was stopped partway or couldn't replace every file, it puts those originals back too. Until every file in it has been replaced, a backup has `(unfinished)` in its name.

## Options

```
RoCs-PC-Fixer.exe [RoCs-PC folder] [--check] [--keep-pid] [--undo] [--yes] [--no-open]
```

## Build

`build.ps1` in the main folder builds it with ShinyForge. On its own:

```
dotnet publish tools/RocsPcFixer -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o dist/RocsPcFixer
```

GPL-3.0, like ShinyForge. Uses [PKHeX.Core](https://github.com/kwsch/PKHeX) (GPL-3.0). No Pokémon are bundled.
