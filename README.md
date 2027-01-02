<p align="center">
  <img src="ShinyForge/Assets/ShinyForge.png" width="110" alt="ShinyForge logo">
</p>

<h1 align="center">ShinyForge</h1>

<p align="center">
  All-in-one Pokémon companion for Windows: automatic shiny hunting, gameplay recording, achievements,<br>
  Pokédex tracking and save management for the <b>Nintendo Switch</b> and <b>Nintendo 3DS</b>.
</p>

<p align="center">
  <a href="https://github.com/Domsanna/ShinyForge/actions/workflows/build.yml"><img alt="Build" src="https://github.com/Domsanna/ShinyForge/actions/workflows/build.yml/badge.svg"></a>
  <a href="https://github.com/Domsanna/ShinyForge/releases/latest"><img alt="Latest release" src="https://img.shields.io/github/v/release/Domsanna/ShinyForge?label=download&color=6d5dfc"></a>
  <a href="https://github.com/Domsanna/ShinyForge/releases"><img alt="Downloads" src="https://img.shields.io/github/downloads/Domsanna/ShinyForge/total?color=12b5cb"></a>
  <a href="LICENSE"><img alt="License: GPL-3.0" src="https://img.shields.io/github/license/Domsanna/ShinyForge?color=1f9d55"></a>
  <img alt="Windows" src="https://img.shields.io/badge/platform-Windows-informational">
  <img alt=".NET 10" src="https://img.shields.io/badge/.NET-10-512BD4">
</p>

<p align="center">
  <img src="docs/images/home.png" width="820" alt="ShinyForge home screen">
</p>

## Features

| | |
|---|---|
| ✨ **Automatic shiny hunting** | Soft resets, wild encounters and fishing on the Switch (FireRed/LeafGreen, Let's Go, Sword/Shield, BD/SP) and the 3DS (X/Y, ORAS, Sun/Moon, USUM, plus the Red/Blue/Yellow/Gold/Silver/Crystal Virtual Console games, over Luma3DS). Stops the moment a shiny appears. The Let's Go, Sword/Shield and BD/SP bot is built in, ported from Sys-EncounterBot.NET. |
| 🔓 **No custom firmware?** | Switch games can still be hunted on an unmodded Switch or Switch 2 through [Pokémon Automation](https://pokemonautomation.github.io/), which ShinyForge starts for you, with an [ESP32-S3 board](https://www.amazon.com/dp/B0BVVGNBB3?th=1). |
| 🥚 **Egg boxes** | A bot for Sword/Shield and BD/SP that fills your boxes with eggs, using an instant egg cheat. In Scarlet/Violet, a bot that empties the picnic basket again and again, using an instant egg mod (938 eggs in one run on a real Switch in Scarlet; not tried in Violet yet). |
| ☄️ **Shiny Minior** | In Scarlet/Violet, takes eggs from the picnic basket until one is a shiny Minior, and tells you your odds first. Eggs have their parent's core colour: use a Ditto with one Minior, or with up to five in different colours. Can keep track of all seven colours until you have each one shiny. Needs an instant egg mod. New: only tested in a simulator so far. |
| 🍰 **Alcremie forms** | A bot that evolves Milcery into all 63 Alcremie forms. It also works on an unhacked Switch, using an ESP32-S3 board and a capture card. |
| 🫖 **Shiny Antique Sinistea** | A bot that catches shiny Antique Sinistea from a Sword/Shield raid den, on a modded Switch. **New:** it has caught two on a real Switch so far (a Sinistea and a Polteageist), so back up your save first. |
| 🔗 **SOS chaining & gift resets** | A Gen 7 SOS chain bot for Sun/Moon and Ultra Sun/Ultra Moon (False Swipe, Adrenaline Orbs, Harvest + Leppa Berry for endless PP, helpers knocked out before one with Pickup can take the berry), and a Partner Cap Pikachu soft-reset hunt for the Ultra Sun/Ultra Moon QR gift. |
| 🧵 **Several hunts at once** | Hunt different games at the same time, a 3DS, a Switch with ShinyForge's own bot and a Switch with Pokémon Automation, each with its own clip buffer. **Running now** on Home lists them all, and Pokémon Automation's programs are followed from its log (counts, hatched species, shinies). Your PC's controller can be kept away from the 3DS while you play the emulator. |
| 🎯 **Stop rules** | Also stop on chosen species, natures or IVs. |
| 🔍 **Encounter viewer & Where to find** | A live window with everything about the wild Pokémon in front of you (Switch games), and every place to get a Pokémon in your game, from PKHeX's encounter data. |
| 🧪 **Optional extras** | Auto-catch and shiny RNG manipulation (FRLG). Both are **off by default** and only run when you turn them on. |
| 🎥 **Recording & shiny clips** | Gap-free recordings in numbered segments, plus an automatic clip and screenshot of every shiny. |
| 📋 **Collection tracker** | Marks every Pokémon in your save in DexTracker (National, Shiny, Form and the game's own Pokédex), and in your Excel Pokédex spreadsheet if you already have one. |
| 🏠 **OpenHome banks** | If you use [OpenHome](https://github.com/andrewbenington/OpenHome) on Windows, every scan of a game's Pokémon, from Red and Blue to Legends: Z-A, also fills that game's own bank in it. Nothing is added twice, and your own Pokémon there aren't touched. **Rescan and sort** also adds Pokémon files you put in the Inspected Pokémon folders yourself, and puts the banks in National Dex order. |
| 📦 **HOME Box Sorter** | Sorts your Pokémon HOME boxes (or only your shinies) and builds a living dex on an unmodded Switch or Switch 2, through an [ESP32-S3 board](https://www.amazon.com/dp/B0BVVGNBB3?th=1) with Pokémon Automation's firmware and your capture card. Names empty boxes too. |
| 🎮 **Turbo button** | Presses the controller buttons you pick over and over, on any Switch or Switch 2 through an ESP32-S3 board, or over WiFi on a modded Switch. |
| 🔎 **Pokémon inspector** | Trade a Pokémon to ShinyForge and get PKHeX's report on it (legal or not, the encounter it matches, form, size and more), then get it back unchanged. |
| 📥 **Extract Pokémon** | Read the open game's whole party and every box and save them all in its Inspected Pokémon folder, skipping what's already there. Needs a console with custom firmware, or ShinyForge's emulator for Gen 1-5. **Won't work on a console that isn't hacked**: use the Pokémon inspector (trade inspection) there for Let's Go, Sword/Shield, Brilliant Diamond/Shining Pearl, Legends: Arceus, Scarlet/Violet and Legends: Z-A. |
| 🕹️ **Play tab** | Play the Game Boy, Game Boy Advance and DS games in ShinyForge (RetroArch with Gambatte, mGBA and melonDS DS, set up for you), with your saves found and your RetroAchievements signed in. |
| 📡 **Wireless trades & Mystery Gift** | Trade with and send Mystery Gifts to Switch games over local wireless through an **[ESP32-S3 board](https://www.amazon.com/dp/B0BYSB66S5?th=1)**, powered by [pokeldn](https://github.com/Decryptu/pokeldn). ShinyForge checks the board, installs pokeldn and its firmware, tells you when the board's firmware is old, and asks for your `prod.keys`. |
| 🗂️ **Checkpoint saves** | Finds your Checkpoint backups on the SD card by title ID, or reads them over WiFi from the SD card inside the Switch / 3DS (Checkpoint's FTP server or ftpd; on the Switch ShinyForge starts the FTP app itself through sys-botbase, then finds your game on the HOME menu / All Software by its icon, opens it and starts the hunt). Lets you pick a backup and copies it to the PC before using it. |
| 💾 **Saves & Game Info** | Reads saves from Red/Blue to Legends: Z-A and exports every Pokémon into a Pokémon HOME-ready folder. Also writes a readable Game Info report. |
| 🦋 **Vivillon patterns** | For Scarlet/Violet: choose the pattern wild Scatterbug, Spewpa and Vivillon have without Pokémon GO, or add a living dex of every pattern. Makes an edited copy of your save and never changes your own. Not tried in the game yet. |
| 🧬 **DexTracker** | [TheNinjask's DexTracker](https://github.com/TheNinjask/DexTracker) is built in as the Living Dex and Pokédex: HOME-style boxes, Shiny and Form Dexes, each Switch game's Pokédex, OT Registry and Hall of Fame. Your dex is kept in a file on your PC and filled in from your saves. |
| ⏱️ **Hunt profiles & timer** | Several hunts side by side, each with its own timer (time spent hunting, start and finish date) and encounters. Switch to another hunt and come back later; a shiny of the target finishes the hunt. |
| 🎮 **3DS controller** | Press 3DS buttons and tap the touch screen from the PC over Luma3DS InputRedirection. |
| 🏆 **Achievements** | Bronze, Silver, Gold and Platinum achievements (50+ per game) for every 3DS and Switch game, tracked from your saves and hunts, with Steam-style pop-ups in ShinyForge and on your Streamlabs stream. Your RetroAchievements progress for the Game Boy to DS games. |
| 📈 **Hunt statistics** | Odds, the chance you'd have found a shiny by now, encounters per hour, ETA and a 24-hour chart, per log or per hunt profile. |
| 🔔 **Alerts, overlay & remote** | Discord / ntfy phone alerts, a stream overlay for OBS / Streamlabs, and a PIN-protected phone remote. |
| ⚡ **Performance** | Shiny clips and recordings are encoded on the graphics card when yours can (tested once on your PC), capture cards that send RGB are asked for a cheaper video format, and Home warns when your processor gets busy. Settings > Performance has it all. |
| 🛡️ **Safety** | A system check every minute, a same-Pokémon guard, IP-change detection, keep-awake, automatic backups, and automatic updates from this page. |

<p align="center">
  <img src="docs/images/games.png" width="49%" alt="Game selection">
  <img src="docs/images/game-page.png" width="49%" alt="A game's Hunt tab">
</p>
<p align="center">
  <img src="docs/images/hunt-options.png" width="49%" alt="Hunt options">
</p>

## Download

Get the newest version from **[Releases](https://github.com/Domsanna/ShinyForge/releases/latest)**:

**Windows**
- **`ShinyForge-Setup.exe`**: the installer, one file, no admin rights needed.
- **`ShinyForge-Portable.zip`**: unzip and run. Everything stays in its folder, so it works from a USB drive.
- **`RoCs-PC-Fixer.exe`** (optional, doesn't need ShinyForge): makes the illegal Pokémon in your [RoCs-PC](https://github.com/ReignOfComputer/RoCs-PC) collection legal where that's possible, and lists what the others need. Your originals are backed up first, and you can undo it. [How it works](tools/RocsPcFixer/README.md).
- **`Bad-Egg-Fixer.exe`** (optional, doesn't need ShinyForge): drop a Pokémon save file on it and it finds the Bad Eggs in the party and the boxes. It restores the Pokémon where that's possible and removes what can't be saved. Your save is backed up first. [How it works](tools/BadEggFixer/README.md).
- **`ShinyForge-How-To-Videos.zip`** (optional): 20 short narrated videos about setting up ShinyForge, several of the bots and other features. More are being made, and each release has the newest set.

ShinyForge checks this page for new versions when it starts. You can also check from **Tools & Updates**. Updates download only the program files (about 130 MB), and your settings, spreadsheets and saves are kept. See the [changelog](CHANGELOG.md).

ShinyForge is Windows-only from 2.1.0 on. Version 2.0.2 was the last macOS / Linux build (still on the releases page, without updates).

See the user guide for details.

### Checking a download

Every download is built from this repository's source by [GitHub Actions](.github/workflows/build.yml), with a
SHA-256 checksum (`SHA256SUMS.txt`) and a signed build-provenance attestation. To check that a file came from that build
(needs the [GitHub CLI](https://cli.github.com)):

```
gh attestation verify ShinyForge-Setup.exe --repo Domsanna/ShinyForge
```

See the [code signing policy](CODE_SIGNING.md) for how releases are built, approved and (soon) signed.

### If Windows blocks the installer

ShinyForge isn't code-signed yet, so Windows may stop the installer the first time:

- **"Windows protected your PC" (SmartScreen):** click **More info**, then **Run anyway**.
- **No "Run anyway" button, or the file won't open after downloading:** right-click `ShinyForge-Setup.exe` → **Properties**, tick **Unblock** at the bottom of the General tab, click **OK**, and run it again.
- **"Smart App Control blocked an app that may be unsafe":** Smart App Control blocks every unsigned program (the portable ZIP too) and has no per-app exception. Until there is a signed release, the only way is turning Smart App Control off in Windows Security → App & browser control - that is your choice, and Windows can't turn it back on without a reset.

Your browser may also warn about the download. Choose **Keep** (in Edge: **...** → **Keep** → **Show more** → **Keep anyway**).

## Requirements

- Windows 10 or 11 (64-bit). The .NET runtime is included.
- **Switch hunting (modded):** a Switch running [Atmosphère](https://github.com/Atmosphere-NX/Atmosphere) with [sys-botbase](https://github.com/olliz0r/sys-botbase), on the same network as the PC.
- **Switch hunting on an unmodded Switch or Switch 2:** no hacks needed. Shiny hunts run through [Pokémon Automation](https://pokemonautomation.github.io/)'s Computer Control, which ShinyForge starts for each game. You need an [ESP32-S3 board](https://www.amazon.com/dp/B0BVVGNBB3?th=1) flashed with their firmware (it acts as a wired controller) and a capture card.
- **3DS hunting:** a 3DS running [Luma3DS](https://github.com/LumaTeam/Luma3DS). Turn on InputRedirection and the debugger in the Rosalina menu, or install ShinyForge Link (ShinyForge's own 3DS module, set up from the app) for faster, more reliable hunts.
- **Wireless trades:** an [ESP32-S3 board](https://www.amazon.com/dp/B0BYSB66S5?th=1) on a USB data cable, and the `prod.keys` from your own Switch.
- **Optional:** FFmpeg (recording), Python 3 (the FRLG hunter), Microsoft Excel (spreadsheets), PKHeX, pokeldn and esptool. ShinyForge offers to install whatever is missing.

The full **User Guide** ships with the program: click **Guide** in the app, or see [`ShinyForge/ShinyForge User Guide.html`](ShinyForge/ShinyForge%20User%20Guide.html).

## Building from source

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download), [Inno Setup 6](https://jrsoftware.org/isinfo.php) for the installer, and Git.

```powershell
git clone --recurse-submodules https://github.com/Domsanna/ShinyForge.git
cd ShinyForge
.\build.ps1        # → dist\ShinyForge-Setup.exe, dist\ShinyForge-Portable.zip, dist\RoCs-PC-Fixer.exe, dist\Bad-Egg-Fixer.exe, dist\SHA256SUMS.txt
```

**Releases are built by GitHub Actions** ([`.github/workflows/build.yml`](.github/workflows/build.yml)) with the same
script: every push and pull request is built, and a version tag (`vX.Y.Z`, matching `version.txt`)
also creates a draft release with all downloads, checksums and build-provenance attestations, which is published by hand.

ShinyForge is an [Avalonia](https://avaloniaui.net) app (`ShinyForge/`) over one library with everything it does (`ShinyForge.Core/`). `tools/SelfTest` tests it (`SelfTest <workdir> ui` draws every page and window, `SelfTest <workdir> achievements` proves every achievement can be done).

Or double-click `Install tools and build.bat`, which installs the SDK and Inno Setup with winget and then builds.

**Version numbers:** versions are `X.Y.Z`. `X` goes up for a rebuild (2.0.0: one app on every system), `Y` for big updates (and `Z` starts again at 0), `Z` for patches and small fixes, such as fixes for error reports. The version is set in `version.txt`, which the build script reads. Releases are tagged `vX.Y.Z`, and the in-app updater compares against the latest tag. Versions up to 1.0.15 were numbered by commit count.

| Folder | Contents |
|---|---|
| `ShinyForge/` | The app (Avalonia `UI`, `Assets`) and the user guide |
| `ShinyForge.Core/` | Everything the app does, without its interface (`Core`: settings and games, `Services`: hunts, recording, saves, HOME sorter, tools...) |
| `PythonBot/` | The FireRed/LeafGreen Switch hunter (Python), bundled with the app |
| `external/pokeldn/` | [pokeldn](https://github.com/Decryptu/pokeldn) (git submodule, AGPL-3.0). ShinyForge uses its official release builds |
| `external/DexTracker/` | [DexTracker](https://github.com/TheNinjask/DexTracker) (git submodule, MIT). `tools/build-dextracker.ps1` builds it into `ShinyForge/Assets/DexTracker` (needs Node.js; the built files are committed) |
| `installer/` | Inno Setup script |
| `tools/SelfTest/` | Test harness: `dotnet run -- <workdir> ui homeplan checkpoint inputredirection health features ...` |
| `tools/RocsPcFixer/` | The RoCs-PC Fixer, a program of its own ([README](tools/RocsPcFixer/README.md)) |
| `tools/BadEggFixer/` | The Bad Egg Fixer, a program of its own ([README](tools/BadEggFixer/README.md)); `tools/BadEggFixer.Test/` checks it on real saves |
| `tools/SwitchProbe/` | Developer tool for finding memory offsets in Switch games ([README](tools/SwitchProbe/README.md)) |
| `ThreeDS/` | ShinyForge Link, the 3DS module, and its launcher. `tools/build-3ds.sh` builds them into `ShinyForge/Assets/ThreeDS` |
| `events/` | Event cards every user's trade bot gets ([README](events/README.md)) |
| `docs/3ds-botbase.md` | The first design for controlling a 3DS, replaced by ShinyForge Link |
| `tools/*.py` | Scripts that build the artwork and sprite assets from PokeAPI |

## Code signing policy

ShinyForge's downloads are not code-signed yet. The [code signing policy](CODE_SIGNING.md) describes how releases are
built from source, who approves them, and how signing will work once it's set up.

## Privacy

ShinyForge has no account, analytics or telemetry. It only connects to other systems for things you start or turn on
(consoles, notifications, error reports, tool downloads), plus an update check that you can turn off.
Details: [PRIVACY.md](PRIVACY.md).

## Credits

ShinyForge is built on the work of many people. Thank you!

- **[PKHeX](https://github.com/kwsch/PKHeX)** (PKHeX.Core): Kurt (kwsch) and contributors. Save reading and Pokémon data.
- **[vivillon-pattern-change](https://github.com/matiasvelizb/vivillon-pattern-change)**: matiasvelizb (AGPL-3.0). The PKHeX plugin the Vivillon patterns window is based on.
- **[sys-botbase](https://github.com/olliz0r/sys-botbase)**: olliz0r. Switch control over WiFi.
- **[Atmosphère](https://github.com/Atmosphere-NX/Atmosphere)**: SciresM and contributors.
- **[SysBot.NET](https://github.com/kwsch/SysBot.NET)**: Kurt (kwsch) and contributors.
- **[Sys-EncounterBot.NET](https://github.com/Manu098vm/Sys-EncounterBot.NET)**: Manu098vm and contributors (the built-in encounter bot).
- **[ldn_mitm](https://github.com/spacemeowx2/ldn_mitm)**: spacemeowx2 and contributors (keeps the Switch on WiFi in Sword/Shield and BD/SP).
- **[nx-ovlloader](https://github.com/ppkantorski/nx-ovlloader)** and **[Ultrahand Overlay](https://github.com/ppkantorski/Ultrahand-Overlay)**: ppkantorski, after WerWolv's nx-ovlloader and Tesla (the overlay menu for ldn_mitm's on/off switch).
- **FRLG RAM research**: [Lusamine](https://github.com/Lusamine/SysBot.NET/tree/moarencounterbots), also used by LegoFigure11's GRASS.
- **[Luma3DS](https://github.com/LumaTeam/Luma3DS)** and Rosalina: AuroraWright, TuxSH and contributors.
- **3DSShinyHunter** (SirSnorealot), **PKMN-NTR** (drgoku282) and **Pokebot-3ds** (SHGliscor): 3DS protocols and memory offsets.
- **[pret](https://github.com/pret)** (pokered, pokeyellow, pokegold, pokecrystal disassemblies): the Game Boy RAM addresses of the Virtual Console games.
- **[NXBT](https://github.com/Brikwerk/nxbt)**: Brikwerk. Optional Raspberry Pi controller bridge.
- **[pokeldn](https://github.com/Decryptu/pokeldn)**: Decryptu and contributors, built on MercuryEnigma's and tornadus' frlg-ldn-trade and kinnay's LDN library. Wireless trades and Mystery Gift.
- **[Pokémon Automation](https://github.com/PokemonAutomation)**: Mysticial and contributors. Computer Control for unmodded Switches, sys-botbase-cpp, and the HOME programs and PABotBase2 firmware the HOME Box Sorter talks to.
- **[RetroAchievements](https://retroachievements.org)**: your Game Boy to DS achievement progress, through their Web API.
- **[RetroArch](https://github.com/libretro/RetroArch)** (libretro, GPL-3.0) with the **[Gambatte](https://github.com/libretro/gambatte-libretro)** (sinamas and contributors, GPL-2.0), **[mGBA](https://github.com/mgba-emu/mgba)** (endrift and contributors, MPL-2.0) and **[melonDS DS](https://github.com/JesseTG/melonds-ds)** (Jesse Talavera and the melonDS team, GPL-3.0) cores: the emulator on the Gen 1-5 games' Play tab, downloaded from libretro's server. **[SharpCompress](https://github.com/adamhathcock/sharpcompress)** (Adam Hathcock, MIT) unpacks it.
- **[esptool](https://github.com/espressif/esptool)** and **ESP-IDF**: Espressif Systems. Firmware installation.
- **[Avalonia](https://github.com/AvaloniaUI/Avalonia)**: AvaloniaUI OÜ and contributors. ShinyForge's interface. **SkiaSharp** and **HarfBuzzSharp** (Microsoft / Mono) for drawing, text and pictures.
- **[Checkpoint](https://github.com/BernardoGiordano/Checkpoint)**: Bernardo Giordano (FlagBrew). The save backups ShinyForge reads, on the SD card or over WiFi.
- **[ftpd](https://github.com/mtheall/ftpd)**: Michael Theall. The FTP server (inside Checkpoint and as its own app) ShinyForge reads the console's SD card through.
- **[DexTracker](https://github.com/TheNinjask/DexTracker)**: TheNinjask (Tiago Bica), MIT. The Living Dex and Pokédex. Built with [Vite](https://vitejs.dev), [vite-plugin-pwa](https://github.com/vite-pwa/vite-plugin-pwa), [PeerJS](https://peerjs.com) and [node-qrcode](https://github.com/soldair/node-qrcode).
- **[OpenHome](https://github.com/andrewbenington/OpenHome)**: Andrew Benington, GPL-3.0. ShinyForge fills its banks by writing its file format; none of its code or files are included.
- **[TPPFLUSH](https://github.com/u93132/TPPFLUSH)**: hlixed (original) and u93132, MIT, building on TuxSH's and Stary2001's InputRedirection clients. ShinyForge's 3DS controller follows its packet layout.
- **[Serebii.net](https://www.serebii.net)** (Joe Merrick) and **[Bulbapedia](https://bulbapedia.bulbagarden.net)** (Bulbagarden): the Pokémon pictures and links DexTracker shows.
- **[PokeAPI](https://github.com/PokeAPI/pokeapi)** and **[PokeAPI/sprites](https://github.com/PokeAPI/sprites)**: sprites for the stream overlay.
- **[FFmpeg](https://ffmpeg.org)**, with Windows builds by [Gyan Doshi](https://www.gyan.dev/ffmpeg/builds/).
- **[OpenCV](https://opencv.org)**, **[NumPy](https://numpy.org)**, **[python-mss](https://github.com/BoboTiG/python-mss)** and **[PyYAML](https://pyyaml.org)**.
- **[ntfy](https://ntfy.sh)**: Philipp C. Heckel. **[Inno Setup](https://jrsoftware.org)**: Jordan Russell and Martijn Laan.
- **Pokédex Tracker spreadsheets**: by Dom, the creator of ShinyForge (earlier versions; still updated if you have them).
- The Pokémon RNG research community, for Gen 3 Method 1.
- **[Transformers.js](https://github.com/huggingface/transformers.js)** (Hugging Face, Apache-2.0) with **[all-MiniLM-L6-v2](https://huggingface.co/sentence-transformers/all-MiniLM-L6-v2)** (sentence-transformers, Apache-2.0; ONNX version by [Xenova](https://huggingface.co/Xenova/all-MiniLM-L6-v2)) and **ONNX Runtime Web** (Microsoft, MIT): the User Guide's question search, running in your browser.

The User Guide has the complete list with licenses.

## License

ShinyForge is free software under the **[GNU General Public License v3.0](LICENSE)**, the same license as PKHeX.Core, which it is built on. The pokeldn submodule, the encounter bot ported from Sys-EncounterBot.NET (`ShinyForge.Core/EncounterBot`) and the Vivillon patterns based on vivillon-pattern-change (`ShinyForge.Core/Services/VivillonForms.cs`) keep their own license (AGPL-3.0). The bundled ldn_mitm build (`ShinyForge/Assets/Switch/ldn_mitm`) is GPL-2.0; see its README for the source.

## Disclaimer

Pokémon and all related names, characters and images are © Nintendo, Creatures Inc. and GAME FREAK inc. Nintendo Switch and Nintendo 3DS are trademarks of Nintendo. ShinyForge is a free, non-commercial fan project. It is not affiliated with, endorsed or sponsored by Nintendo, The Pokémon Company, Creatures Inc. or GAME FREAK inc.

ShinyForge's own Switch and 3DS hunts need custom firmware (Pokémon Automation doesn't). Use custom firmware only on consoles you own, back up your saves, and play offline when using homebrew. You use ShinyForge at your own risk.
