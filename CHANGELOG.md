# Changelog

All notable changes to ShinyForge. Versions are `X.Y.Z`: `X` for a rebuild, `Y` for big updates, `Z` for patches and small fixes. Up to 1.0.15 the last number was the build number (the count of git commits), so older entries say "build N" = version 1.0.N.

## 3.10.0

Two new features: a tool that repairs Bad Eggs in your save, and a button to suggest what ShinyForge should do next.

### Added
- **Bad Egg Fixer, a separate download (`Bad-Egg-Fixer.exe`).** Drop a Pokémon save file on it, from Ruby and Sapphire up to Legends: Z-A, and it lists every Bad Egg in the party and the boxes with what's wrong. Where the Pokémon's data is still there, it's restored. What can't be saved is removed, and empty slots the game shows as Bad Eggs are cleaned up. You choose for each one, your save is backed up first, and it doesn't need ShinyForge.
- **Suggest a feature.** A button in the sidebar, under Guide. Type your idea and press **Send to GitHub**. Only your text and ShinyForge's version are sent, and suggestions are public. If the GitHub CLI is signed in on your PC it's posted right away. Otherwise GitHub opens in your browser with the text filled in, and you press **Create** there.
- **14 more How To videos, 34 in all (`ShinyForge-How-To-Videos.zip`).** SOS chaining in two parts, recording and console frames, the Play tab, Vivillon patterns, the Turbo button, phone and Discord alerts, the stream overlay and phone remote, saves with the HOME export and Game Info, the collection tracker and DexTracker, OpenHome banks, achievements, Bad Egg Fixer, and Suggest a feature.

### Changed
- **New pictures in the guide and the README.** Every picture that shows the sidebar was taken again, with the new button.

### Fixed
- **Saves tab: View Game Info said "Export first" even after an export.** It looked for the report in the wrong folder. It opens the one in the game's `HOME exports` folder now.
- **Tools & Updates: 3DS Capture showed a warning that wasn't your PC's fault.** Its website now only opens in a web browser, so ShinyForge can't look for updates there. The row says so, and the update check no longer counts it as a failure. When the website lets programs in again, the check works as before.
- **Play tab: a new game closed before its first save was called damaged.** ShinyForge said the save couldn't be read. Nothing was wrong: there just wasn't a save yet, and that's what it says now.

## 3.9.3

The first How To videos, and fixes for the problems found while filming them.

### Added
- **How To videos, a separate download (`ShinyForge-How-To-Videos.zip`).** 20 short narrated videos, each about one part of ShinyForge. Setting up: the tour, installing, a modded Switch, settings and the portable copy. Bots: the Sword and Shield encounter bot, Overworld scan, Max Lair, Egg boxes, Alcremie forms, Shiny Antique Sinistea, Partner Cap Pikachu and the Python bot. And stop targets, where to find a Pokémon, the encounter viewer, hunts and statistics, shiny clips, safety and fixing problems, FullDex and mGBA saves, and RoCs-PC Fixer. Videos about the other bots and features will follow.

### Fixed
- **Encounter bot: on a new installation it stopped at the very first Pokémon, shiny or not.** Its Shiny Target started on DisableOption, which means shiny or not doesn't matter. It starts on AnyShiny now. If your bot had no stop condition at all, ShinyForge changes this for you, once. Any other condition you set stays as it is. If you turn Shiny Target off yourself, the bot's log says that it will stop at the first Pokémon.
- **Encounter viewer: Save & read the map didn't save with sys-botbase-cpp,** the version ShinyForge installs. The viewer pressed the buttons through a second connection, and sys-botbase-cpp only listens to one, so nothing happened and no error was shown.
- **Encounter viewer: This session repeated the Pokémon walking on the map** every 2 seconds in Sword and Shield. Each one is listed once now, and the alert sound plays once for it too. In Scarlet and Violet, a Pokémon isn't listed again when its place in the map list changes.
- **Encounter viewer: a Dunsparce walking on the map in Sword or Shield was called the rare Three-Segment one.** The game doesn't say that until the battle starts, so the viewer doesn't either.
- **Encounter bot: wrong stats in the log.** Walking in the grass in Sword and Shield could log an Electrike with 54,823 HP. The stats are now calculated from the level, nature, IVs and EVs, in the bot's log and in `encounters.csv`. Shiny checks and IVs were always right.

## 3.9.2

A check of the whole program: bugs fixed, code cleaned up, and every document compared with what ShinyForge really does.

### Fixed
- **FireRed/LeafGreen hunter: a shiny could be lost.** If the hunter stopped with an error right after it found one, for example because `encounters.csv` was open in Excel or the WiFi dropped during auto-catch, ShinyForge started it again and that reset the game. The find is now held from the moment it's seen, and nothing is pressed until you answer. Encounters that can't be written to the log are kept and added later, and a damaged counter file is rebuilt from the log.
- **Play tab: progress could be overwritten.** When your save file was changed by something else while you played, or the emulator was closed the hard way, one of the two could replace the other. Both are kept now, next to each other. For a new game the tab also shows the right save file.
- **Backups: a new folder after every start.** ShinyForge made another backup folder for the same file each time it was started, so old backups piled up and the number of copies to keep wasn't respected. Each file has one folder now. The old folders are merged into it at the next backup of that file, and then only the newest copies are kept: 20 for a save and 3 for a spreadsheet, unless you changed that in Settings > Backups.
- **Closing ShinyForge while a bot runs.** The trade bot, the Pokémon inspector and the HOME Box Sorter now get the time to put everything back, such as the Pokémon in box 1 slot 1, before ShinyForge closes.
- **Keep the computer awake** covers every bot now, also the encounter bot, SysBot.exe, the HOME Box Sorter and the turbo button.
- **OpenHome: an ordinary Game Boy Pokémon could turn up shiny.** About 1 in 4,096 did. Pokémon that are in your banks already stay as they are.
- **The part that reads your saves didn't update itself** on a PC where ShinyForge doesn't find PKHeX: an old test build in NuGet's list was taken for the newest version.
- **FullDex and pokeldn couldn't be installed** when ShinyForge's data is on another drive than Windows, for example with the portable version on a USB stick.
- **Damaged files aren't overwritten.** When a file with your hunts, achievements or bot settings can't be read, ShinyForge keeps a copy of it before it starts a new one. More files are written in one go, so a crash or power cut can't cut them off.
- **Phone remote:** a device that connects and sends nothing can't block it any more.
- Recordings and clips that didn't start no longer leave FFmpeg running or the capture card in use, and a portable copy is never copied into itself.

### Changed
- The guide, the README and the privacy page were corrected. The privacy page now also lists signing in to RetroAchievements on the Play tab, the pictures and clips posted to your Discord, DexTracker's pictures and its sync with another device.

## 3.9.1

### Added
- **Vivillon patterns, for Scarlet/Violet.** A new button on the Saves tab. Choose which of the 19 patterns wild Scatterbug, Spewpa and Vivillon have, as if a postcard was just sent from Pokémon GO (it lasts about 24 hours). It can also add a living dex to your boxes: a Vivillon of every pattern, with Scatterbug and Spewpa too if you like, shiny or not.
  - **Your own save is never changed.** ShinyForge makes an edited copy in the game's new **Edited saves** folder, ready to restore with Checkpoint or JKSV. The trackers and achievements don't read that folder.
  - Only empty box slots are used. No room? Save the living dex as `.pk9` files instead.
  - The Poké Ball pattern is the official 2014 gift: never shiny, and PKHeX marks it as missing a Pokémon HOME tracker, because only HOME can give it one.
  - **Not tried in the game yet.** The edited saves were checked with PKHeX only. Keep a backup of your save.
  - Based on [vivillon-pattern-change](https://github.com/matiasvelizb/vivillon-pattern-change), a PKHeX plugin by matiasvelizb.

## 3.9.0

### Added
- **RoCs-PC Fixer, a separate download (`RoCs-PC-Fixer.exe`).** It goes through your RoCs-PC collection, finds every Pokémon PKHeX calls illegal, and makes it legal where that's possible, so the trade bot has more to give. It finds the folder by itself and doesn't need ShinyForge.
  - Most repairs keep the PID, IVs and trainer. Pokémon whose PID and IVs can't exist together only get new ones if you say yes.
  - The originals go in a backup zip first, and Undo puts them back. Check only writes a report and changes nothing in the collection.
  - What it can't fix is copied to an Illegal folder, with a text file that says what each one needs. Pokémon that need a Pokémon HOME tracker are listed there: it never makes one up.
  - In our copy of the collection (67,036 Pokémon, 15,776 of them illegal) it made 15,519 legal. 28 need a HOME tracker and 229 can't be fixed automatically.

## 3.8.1

### Added
- **Shiny Minior, for Scarlet/Violet.** A new bot on the Hunt tab for a modded Switch with an instant egg mod (it isn't part of ShinyForge). Put a Ditto and one to five Minior in your party, start a picnic, stand in front of the basket and press Start. The bot takes eggs out until one is a shiny Minior, says which box and slot it's in, and sends you an alert.
  - An egg always has the core colour of its own parent, never a random one. Use a Ditto and one Minior for one colour at a time, or a Ditto and up to five Minior with different cores for several at once. ShinyForge says so before you start.
  - It reads your party and Shiny Charm from the last save and tells you your odds, for example 1 in 512 with a Ditto from a game in another language and the Shiny Charm. It also says what would make them better.
  - **Every Colour** in Bot settings goes for a shiny of all seven core colours. The bot looks in your boxes and party which ones you have, hunts the missing colours in your party, and then says which Minior to put in next, with their boxes and slots. Tick the shiny colours you keep in Pokémon HOME, so they aren't hunted again.
  - Set How Many Shinies for more than one of the same colour. It hatches and releases nothing, and you save the game yourself.
  - **Not tried on a real Switch yet: this bot has only run in a simulator.** It's built on the picnic egg bot, which has run on one. Back up your save and watch the first run.

### Fixed
- **Trade bot: the Events folders of your RoCs-PC collection are used now.** Giveaways, the Pokédex trade and Chosen Pokémon only read a game's Collection and RNG & Shiny folders. Now they read its Events folder too: for Scarlet and Violet 38, 39 and 40, for Legends: Z-A 41, 42 and 43. The shared "Gen VIII - Events" folder is used for Sword, Shield, Brilliant Diamond, Shining Pearl and Legends: Arceus, each with the files made for it. ShinyForge recognises the folders by the game's abbreviation in their name, so a new or renumbered folder is found by itself.
- **Trade bot: every file can be picked under Chosen Pokémon.** The list had one line for each species, form, gender and shiny, so a second file of the same kind, like an event Charizard next to the one from the Collection, couldn't be chosen. Each has its own line now, with its folder, OT and level. Eggs are in the list too: they're only given when you tick them. Files PKHeX doesn't call legal aren't listed any more (before, they were skipped when their turn came), and the line under the list says how many were left out. What you ticked before stays ticked.

## 3.8.0

### Added
- **OpenHome: every game's bank is filled now, also the Game Boy, Game Boy Advance and Nintendo DS games.** Until now it started at X and Y. Scan the game with Extract Pokémon (in the Play tab, or on the Virtual Console for Red to Crystal), or press Fill OpenHome now on the Collection tab for what you scanned before. FireRed and LeafGreen on the Switch work too, and use your FireRed and LeafGreen banks.
  - Game Boy Pokémon you put in OpenHome yourself are recognised and not added again, and one that levels up or evolves is updated in its place.
  - A shiny Game Boy Pokémon is shiny in OpenHome too.

### Changed
- **Extract Pokémon: tried on a real Switch in seven games.** Sword, Shield, Brilliant Diamond, Legends: Arceus, Scarlet, Violet and Legends: Z-A: the scan found and saved their Pokémon. Shining Pearl has only been tested in a simulator. The guide says so, and what to do when the Switch closes the connection.

### Fixed
- **OpenHome: the same event Pokémon in two games no longer overwrites the first one.** Event Pokémon like the shiny Treasures of Ruin (Wo-Chien, Chien-Pao, Ting-Lu, Chi-Yu) have the same ID in Scarlet and Violet, and OpenHome can keep only one Pokémon per ID. Scanning the second game could replace the first game's one in its bank. ShinyForge now leaves the one that's there alone and says which one wasn't added. It's still saved in the game's Inspected Pokémon folder.

## 3.7.0

### Added
- **OpenHome: Rescan and sort.** A new button on a game's Collection tab reads the Inspected Pokémon folders again, for all games or only this one. Pokémon files you put in a folder yourself are added to that game's bank in OpenHome, and the bank is put in National Dex order. Nothing is added twice, no Pokémon is changed by the sorting, and boxes you gave a name in OpenHome stay as they are. If OpenHome is open, it happens as soon as you close it. Filling the banks after a scan works as before.

### Changed
- **Picnic eggs: proven on a real Switch.** On 29 December 2026, in Scarlet, the bot filled every box: 938 eggs in 46 minutes, about 3 seconds an egg, without a stop. The guide, the README and the bot's own text no longer call it "not proven". They say what has only run in a simulator: Violet, a set number of Max Eggs, and naming a shiny egg.

### Fixed
- **OpenHome: a bank could stay unfilled with "Access to the path is denied".** It happened when the Collection tab, or another program, read a file at the very moment ShinyForge saved it. ShinyForge now waits its turn and tries again.

## 3.6.3

### Changed
- **Shiny Antique Sinistea: the first Sinistea is caught on a real Switch.** On 29 December 2026, in Sword at the Old Cemetery, the hunt took 23 minutes: it skipped 3,130 days, found the Antique Form on the second raid and caught it on the first try. The bot changed moves each turn there too. The guide, the README and the bot's own texts say what is proven now, and what has only run in a simulator: the third and fourth move, going on from a disabled move, more than one catch in a row, and the other two dens.

### Fixed
- **An empty extra hunt could appear after a catch.** When an encounter bot found its Pokémon, the hunt was finished correctly, but a new, empty one could start in the second before the bot had stopped. That no longer happens. If you have one on the Hunts page, you can delete it.

## 3.6.2

### New
- **Picnic eggs, for Scarlet/Violet.** A new bot on the Hunt tab for a modded Switch with an instant egg mod (it isn't part of ShinyForge). Start a picnic, stand in front of the basket and press Start. The bot takes the eggs out, closes the basket so it fills again, and goes on until every box is full, or until it has as many as you set in Max Eggs. It names shiny eggs with their box and slot. It hatches and releases nothing, and you save the game yourself.
  - **Not proven on a real Switch yet: it has only run in a simulator.** Back up your save and watch the first run.
- **ShinyForge tells you when your ESP32 board's firmware is old.** It checks when you plug the board in, and when ShinyForge starts with it plugged in. Before, it only checked while the Wireless trades window was open.
  - The trade board (pokeldn) is compared with pokeldn's newest release, and **Update the board** installs it after asking you.
  - The controller board (HOME Box Sorter, Turbo button, Alcremie forms) is compared with the firmware in your Pokémon Automation folder. You update that one yourself; **How to update** shows where.
  - A board on a USB-serial socket is checked once you've used it in ShinyForge. Unknown devices are never opened, and a board that's in use is left alone.

### Changed
- **Shiny Antique Sinistea: your Pokémon uses all four of its moves in the raid.** Before, the bot pressed A, which picked the same move every turn. When Polteageist's Cursed Body disabled that move, it kept choosing it for up to two minutes. Now it picks the next move each turn, and when a move is disabled or out of PP, it goes on to another one.
  - Give your Pokémon four attacks that work on Ghost types. The bot doesn't tell attacks from other moves, so a move like Protect costs a turn.
  - It sees when the battle waits for a move on your capture card's picture, or in the game's memory without one. If neither works, it tries another move every two minutes.
  - **Only tested in a simulator so far.** The battle menu is recognised on pictures of a real raid, but no real raid has been fought this way yet.

### Fixed
- **Shiny Antique Sinistea: the game didn't restart, and the bot pressed A in the Bag.** On a real Switch, the bot tried to go back to its save, but the game stayed open. It gave a Pokémon the same Potion again and again until it gave up. Now:
  - It checks that the game has really closed, and tries again when the HOME button didn't work. If the game can't be closed, it stops and says so.
  - It gets out of an open menu with B instead of pressing A there.
  - When you or another bot saved the game after the last run, the saved raid can be gone. The bot now notices that and looks for the next shiny raid, instead of stopping with an error.
  - It only counts the Pokémon you asked for. With **Polteageist Too** off, going on with an old hunt could count a shiny Antique Polteageist you already had, and stop with "Caught" after a few seconds. An old saved raid of a Polteageist is now dropped too, when you don't want one.
  - It sends nothing to the Switch while the game starts. With a cheat file for the game on the SD card (like the instant egg cheat), a button press at that moment could crash the whole Switch: Atmosphère's error screen, program 010000000000000d.
  - **It has now caught its first one on a real Switch:** a shiny Antique Polteageist in Sword, on 29 December 2026, in a run of about 20 minutes. Closing and reopening the game, dropping a raid that is gone, rolling, catching and saving all worked there. Catching a Sinistea, and more than one in a row, has only run in a simulator so far.
- **Bots that restart Sword/Shield, Brilliant Diamond/Shining Pearl or Let's Go could crash the Switch.** With a cheat file for the game on the SD card, a button press while the game started could end in Atmosphère's error screen (program 010000000000000d). The soft reset, Keldeo and fossil bots, the Brilliant Diamond/Shining Pearl RNG bot and the Let's Go bot now send nothing while the game starts, also when you press Stop at that moment. When the game closes with an error while it loads, they open it again just as carefully. The first two restarts of a run can take 10 to 20 seconds longer, while the bot learns what your Switch asks before it opens the game. After that they're about as fast as before. These bots have only been tested in a simulator with this change.
- **Opening a game from ShinyForge could crash the Switch the same way.** ShinyForge asked the Switch again and again whether the game was running, right while it started. Now it waits 10 seconds first, also when something goes wrong, so opening a game takes a little longer. It also took a black screen for "Who is using the software?" and could press buttons then. Only tested in a simulator.
- **Reading FireRed/LeafGreen on the Switch by itself could hit another game's start.** The achievements looked at the Switch every 6 minutes, whatever game was open, and so did **Monitor automatically** on the Collection tab every 5 minutes. With a cheat file for the game that was just starting, that could crash the Switch the same way. Now they only read while ShinyForge knows FireRed/LeafGreen is open, and stop when it sees something else. If you open the game yourself, press **Check now** (achievements) or **Sync now** (Collection tab) once to start them.
- **The encounter viewer kept reading the Switch while you changed games.** It read every 2 seconds, also while no game was open, so with a cheat file for the next game it could crash the Switch the same way. Now it stops when the game closes, when another game is open, or when the connection is lost, and says so. Press **Read now** when the game is open again. When a ShinyForge bot restarts the game, the viewer goes on by itself.
- **The update check asked the Switch for its sys-botbase version,** when ShinyForge started and every hour, which could hit a game's start the same way. Now it uses the version the Switch said the last time you used it with ShinyForge, and never contacts the Switch.
- **Wireless trades could call old board firmware up to date.** It compared the board with the firmware file on your PC, which could be old itself. Now it compares with the newest release.
- **Alcremie forms with the ESP32 board: stopping while a Milcery evolved could call the evolution off.** The bot pressed B to get back to the overworld, when you stopped it or pressed Start again. Now it lets the evolution end first, so Stop can take a little longer at that moment. Stopping just as a finished Alcremie was put in its box no longer keeps the bot from going on, either. Only tried in a simulator so far.

## 3.6.1

### New
- **Shiny Antique Sinistea, for Sword/Shield.** A new bot on the Hunt tab for a modded Switch. It stands in front of a Crown Tundra den that can have the rare Antique Form, works out the den's next shiny raid from the game's memory, skips the days to it with the Switch's clock over WiFi, and rolls until that raid is an Antique Sinistea. Then it saves, fights the raid and catches it. It stops after two, or as many as you set.
  - A lost raid or an escaped Sinistea costs nothing: the bot goes back to the save in front of the raid.
  - It can also stop in front of the shiny raid, so you can catch it yourself.
  - After a Wishing Piece, the game can count skipped days late, and more of them than were skipped. The bot waits for the den to follow, and works out the way to the shiny raid again if it went past it.
  - **Not proven on a real Switch yet: it has never caught one there.** Skipping a day and the Wishing Piece worked there, the rest has only run in a simulator. Back up your save and watch the first run.

### Changed
- **The HOME Box Sorter shows its error report before sending it.** You can read the whole report and change or delete anything in it, and nothing is sent until you press **Send to GitHub**. Before, it was posted without being shown when the GitHub CLI was signed in on your PC. The privacy page now describes this too.
- **Clearer guide and README.** The guide says SysBot.exe only has to be up to date if you still have it, the update size is the same everywhere (about 130 MB), and the README's long shiny hunting box is split up.

## 3.6.0

### New
- **Your Pokémon in OpenHome, one bank per game (Windows).** If you use [OpenHome](https://github.com/andrewbenington/OpenHome), every finished scan (Extract Pokémon, Read my Pokémon, trade inspection) now also puts that game's Pokémon in its own OpenHome bank. For X and Y and every later game.
  - It uses the bank you already have for the game (like "Pokemon Shield"), or makes one.
  - OpenHome has to be closed while its bank is filled. If it's open, ShinyForge waits and fills it when you close it.
  - Scanning again never adds a Pokémon twice. One that levelled up or evolved is updated, one you released or moved in OpenHome isn't put back, and one that left the game stays in the bank.
  - Pokémon you put in OpenHome yourself are never changed. OpenHome's bank file is backed up before every change.
  - Turn it off, or fill a bank right away, on the game's **Collection** tab.

## 3.5.1

### Changed
- **The SOS bot stops before the caller uses Struggle.** When one of the caller's moves stays at 0 PP, its Leppa Berry is gone: the bot warns you, and stops with the battle open before the last PP is used, so you can give it another berry. Tested in the simulator only.

### Fixed
- **The SOS hunt window keeps your ticked knock-out moves.** Opening and closing it ticked every move again for the Pokémon that knocks out helpers and for the Imprison Pokémon, so the next chain used moves you had unticked.

## 3.5.0

### New
- **Egg boxes, for Sword/Shield and Brilliant Diamond/Shining Pearl.** A new bot on the Hunt tab for a modded Switch with an instant egg cheat. Turn the cheat on, stand in front of the person who hands out the eggs and press Start. It collects eggs until every box is full (or as many as you set in Max Eggs), saves and stops. It hatches and releases nothing.
  - **Collects like Pokémon Automation's egg programs:** A talks to the lady and takes the egg, then only B goes through the rest of the dialogue.
  - In Sword/Shield it walks a little beside the Nursery before each egg, because the game only makes an egg after a step, even with the cheat.
  - Every egg is checked in the game's memory. It says so when the cheat doesn't work, for example because its code is for another version of the game.
  - It can be stopped at any time and goes on where it was, also after a dropped connection.
  - An earlier build of it collected eggs on a real Switch in Sword. Shield and Brilliant Diamond/Shining Pearl were only tested in a simulator.
- **Alcremie forms, for Sword/Shield.** A new bot on the Hunt tab for a modded Switch. It finds the Milcery in your boxes, plain or shiny, and evolves them into all 63 forms: each gets the right sweet from your Bag (or, if you have none, straight in the game's memory), the Switch's clock is set to day, night or 7:30 PM over WiFi, the log names the form before the spin, and the result is checked. The Alcremie are sorted in three boxes in the order of Serebii's list. It can also leave the clock alone and wait for the real time.
  - Three forms were made on a real Switch in Sword, all with a quick daytime spin. The night, long, counterclockwise and 7:30 PM spins have only been tested in a simulator, so try a few forms first.
- **Alcremie forms on a Switch that isn't hacked (ESP32 board).** The same 63 forms with an ESP32-S3 board and a capture card. The bot reads the picture to find the Milcery, gives each one its sweet from the Bag, changes the time in System Settings, spins, checks the new cream by its icon and sorts the forms. It needs the game and the Switch in English, and Synchronize Clock via Internet turned off.
  - **New, so try one form first.** Going through the menus, moving Pokémon in the boxes and giving sweets from the Bag were tried on a real Switch. Evolving, changing the clock and the board itself have only been tested in a simulator.

### Fixed
- **Saving a file no longer fails when a virus scanner holds it for a moment.** ShinyForge tries again for a second.

## 3.4.1

### Changed
- **The user guide covers Extract Pokémon and helpers with Pickup in full**: steps, what each game needs, fixes for common problems, and new pictures of the game pages, Extract Pokémon and the Turbo button.

## 3.4.0

### New
- **Extract Pokémon.** A new button at the top of every game's page reads the open game's party and all its boxes, and saves a copy and a report of each Pokémon in the game's Inspected Pokémon folder. Pokémon already saved are skipped; one that levelled up or evolved replaces its old copy. Reading a console needs custom firmware: a Switch with sys-botbase, or a 3DS with ShinyForge Link (X/Y to Ultra Sun/Ultra Moon, and Red to Crystal on the Virtual Console). Gen 1-5 games are read from the save of ShinyForge's emulator (Play tab).
  - **Some games won't work on a console that isn't hacked.** Each game's window says so. Use trade inspection (one Pokémon at a time, with the ESP32 board) for Let's Go Pikachu/Eevee, Sword/Shield, Brilliant Diamond/Shining Pearl, Legends: Arceus, Scarlet/Violet and Legends: Z-A. X/Y to Ultra Sun/Ultra Moon need a second, hacked 3DS for it.
  - **No trade inspection:** FireRed/LeafGreen on the Switch need a hacked console. Game Boy Advance and DS games, and Japanese Green, can't be read from any console, only from the Play tab.

### Changed
- **The Pokémon inspector keeps the copy of a Pokémon that left the game** when its clone is still there. Before, reading the game again deleted it.

### Fixed
- **Game Boy Pokémon no longer count as one.** They have no encryption constant or PID, so in the Inspected Pokémon folder and the trackers each took the place of the one before. Now they're told apart by trainer, DVs and evolution family.
- **FireRed and LeafGreen on the GBA and on the Switch** keep their inspected Pokémon apart.
- **A hurt or healed Pokémon isn't saved again** by the inspector.
- **Helpers with Pickup no longer get the time to take the caller's Leppa Berry.** A helper with Pickup that's still standing when the caller eats its berry can take it. Harvest then has nothing to grow back, and the caller later runs out of PP, uses Struggle and knocks itself out - most likely how two long Meowth chains ended (at 273 and 134). Now such a helper is knocked out with the move that never misses (Moonblast before Play Rough, for example), whatever order you picked, and healing and PP items wait for a turn without it when that's safe. The plan says when the Pokémon you hunt can have Pickup, and warns if your knock-out moves can miss.

## 3.3.6

### Fixed
- **The SOS bot no longer attacks the caller by mistake.** On Ultra Sun and Ultra Moon, the trainer or a Smeargle passing the top of the screen at night could look like a helper's name box. With no helper out, the knock-out move then hit the caller and ended the chain. Now the bot looks for the helper's own HP bar, twice, and never attacks before the first helper of a chain has come. A helper that survived a hit is also seen by day now.

## 3.3.5

### New
- **Turbo button.** A new page in the sidebar: pick buttons from the Switch controller and ShinyForge presses them over and over until you stop it, up to 15 times a second, all at the same time or one after another. Works on any Switch or Switch 2, modded or not, through an ESP32-S3 with Pokémon Automation's firmware, or over WiFi on a modded Switch with sys-botbase (up to 8 a second). It keeps going while you use other pages, and Running now lists it.
- **POWER in the 3DS controller.** Click it to open the 3DS's power screen, or hold it for 2 seconds to turn the 3DS off. It works with or without ShinyForge Link.

### Fixed
- **Imprison is used when you pick it.** With "Use Imprison" ticked and an Imprison Pokémon picked, the SOS plan still left Imprison out when the caller had no move that ends the battle. Now the picked Pokémon always uses Imprison as its first move when it comes in, whether a helper is out or not, then knocks out helpers as before. On Auto, a Pokémon that comes in to knock out helpers uses it first too if it knows it.
- **A stopped SOS chain goes on where it was.** Stop the chain (or close ShinyForge) at any time and press Start again in the same battle: the bot lets the turn finish, reads the chain, who is in battle and the caller's HP from the game, and goes on from there. Set-up moves already used aren't used again, and Imprison isn't repeated while it's still in effect. Before, Start could take the Pokémon in battle for the lead and do the set-up again with the wrong Pokémon's moves.
- **Shiny odds on Sun and Moon past a chain of 255.** Their chain counter starts over after 255, and the shiny odds, perfect IVs and Hidden Ability chance with it - the SOS window, stream overlay and remote kept showing the best odds. Now they follow the game, and the log says when it happens. Ultra Sun and Ultra Moon keep their best odds.
- **The SOS window says whether the Shiny Charm is counted** in the odds (read from your Bag).
- **A helper already out when the chain starts is checked too**, so a shiny one is never knocked out unseen.
- **Switches bring in the right Pokémon after a restart.** The bot reads the battle's Pokémon list instead of assuming its order, and checks every turn who is in battle.
- **Playing the 3DS with a PC controller works again.** The 3DS controller window stopped reading the controller with a thread error.
- **You're told when a chain ends by itself.** If an SOS chain stops without finding your target, you get a notification with the reason.
- **Imprison no longer leaves the caller without moves.** Imprison also blocks the caller's harmless moves when its Pokémon knows them. A Meowth left with only Growl ran out of PP before its Leppa Berry was back, used Struggle and knocked itself out at chain 273. Now the hunt doesn't start when Imprison would block every move the caller knows, the check before the start warns when only one would be left, and Auto leaves Imprison out if there's nothing it needs to stop.
- **Imprison is checked.** If its PP didn't go down (a missed tap, or the Pokémon couldn't move), the bot uses it again before anything else.

## 3.3.4

### New
- **Edit the SOS plan.** The SOS hunt window's plan has an **Edit the plan** button: every choice of the plan in one place (who False Swipes and its knock-out move, who knocks out helpers, Imprison, the Harvest set-up, Adrenaline Orbs), and the plan changes as you pick. It shows **Your plan (edited)** when anything isn't Auto; **Back to Auto** undoes it.
- **Pick who knocks out helpers.** Another party Pokémon can do it: once the caller is at 1 HP it comes in and stays in, knocking out each helper with the moves you tick (the next one when PP runs low or a move fails twice). If the caller heals, the False Swipe Pokémon comes back for it. With Imprison in use the Imprison Pokémon still does it, since it has to stay in.

### Fixed
- **SOS hunt problems stand out.** A plan or pre-start check problem now shows a red ✕ and red text (before, it had no icon).

## 3.3.3

### New
- **Max Lair keeps other shinies and goes on.** With "Keep shinies" on (the default), a shiny that isn't the legendary - a shiny Frosmoth on the way to Zygarde - is caught, gets its clip and an alert, and the bot starts the next adventure. Only the legendary stops the bot and finishes the hunt (or, when the stop conditions name a species, that species). Before, "any shiny" stopped the bot on the first shiny of any kind.
- **Encounter-bot hunts count their encounters.** A hunt run by ShinyForge's Switch encounter bot showed 0 encounters. Now every Pokémon the bot reads counts, and in Max Lair every adventure (talking to the lair lady) counts as one, until the shiny is found. Hunts from before are counted from ShinyForge's log.
- **Shiny clips are posted to Discord.** The clip itself is uploaded to your Discord channel with the alert. A clip over Discord's 10 MB limit is made smaller first (540p-720p; an 80-second Max Lair clip fits whole), and the original stays on the PC.

### Fixed
- **The encounter bot stops when the game freezes.** When a Switch system module crashed during a Dynamax Adventure (Nintendo's bcat service), the game stayed on screen without answering and the bot kept pressing buttons for 48 minutes, attaching its controller again every 3. Now, when attaching the controller again twice hasn't helped (about 9 minutes without progress), the bot stops, says the game or Switch seems frozen and where Atmosphère keeps its crash report, and sends an important notification.
- Clip files were named "Shiny_Shiny Zygarde..."; now "Shiny_Zygarde...".

### Faster
- **Capture cards that send RGB are asked for a video format.** A card whose default picture is RGB (which FFmpeg then has to convert, about twice the work) is asked once for 30 pictures a second in NV12 / YUV instead. Cards that already send a video format (an Elgato 4K60 Pro sends YUY2) are left as they are - measured on the card, asking for anything else saves nothing.
- **Hunt logs are read only when they change.** The hunt timer, Running now and the game pages asked for the same 3DS / SOS chain logs every few seconds and each time read them from the start (twice); now a log is read again only when it grew.
- Handles of other programs looked at every few seconds (Pokémon Automation, the busy-processor check) are let go right away.

### Changed
- README, user guide and privacy page brought up to date: the SOS chain bot, Partner Cap Pikachu hunt, several hunts at once, the Play tab, the encounter viewer, the Pokémon inspector and the performance settings are listed; the hunt rule (one active hunt per game, shared by its two versions) and what updates without asking (the PKHeX library, Project Pokémon's event files) are described correctly.

## 3.3.2

### Fixed
- **Hunts of different games no longer get mixed up.** Sword/Shield, Brilliant Diamond/Shining Pearl and Let's Go were one "bot" for hunt profiles, so only one of their hunts could be active: a Sword hunt (encounter bot) and a Brilliant Diamond hunt (Pokémon Automation on another Switch) kept pausing each other, a shiny from Sword could finish the Brilliant Diamond hunt, and Pokémon Automation's hatched species could name the Sword hunt. Each game pair now has its own active hunt.
- **Long Pokémon Automation runs are followed to the end.** ShinyForge read only the last 512 KB of PA's log to see which program runs and which game a shiny is from; a run of a few hours (an egg loop) writes more than that, so the run looked stopped and a shiny would have been missed (no clip, no notification, the hunt not finished). The whole run is known now - also across the new log file PA starts every ~50 MB (it was taken for PA starting again, so the run was forgotten), and when ShinyForge is opened after one.

## 3.3.1

### Added
- **The Pokémon an egg hunt hatches is recognised.** Pokémon Automation's Shiny Egg Loop (the copy ShinyForge sets up) writes the name of what hatches into its log; ShinyForge names the Brilliant Diamond / Shining Pearl hunt after it when the hunt has no target yet, shows it in Running now and records it when the hunt finishes with a shiny.

### Fixed
- **Dynamax Adventure shiny clips show the shiny.** The encounter bot reads an adventure's results before the game shows them, so the clip was saved about 20 seconds too early. The shiny is now announced (clip, notification, hunt finished) once the catch screen shows it.
- **No second "find" when the Dynamax Adventure bot is started again** on an adventure's result list: those results were counted again (a second clip and a hunt finished after 50 seconds). They're left alone now.
- Pokémon Automation's log is found when PA is started from its Binaries64 folder too (its counts, shinies and Running now).

## 3.3.0

### Added
- **Several hunts at once.** A 3DS hunt, the Partner Cap Pikachu hunt and SOS chains keep running when you open another game, with their clip buffer and recording; go back to the game to see them. One 3DS, a Switch run by ShinyForge and a Switch run by Pokémon Automation can all hunt at the same time, each with its own count, timer and shiny clip.
- **Running now on Home** lists every hunt with its game and count, Pokémon Automation's program and its numbers, recordings and the trade bot, with **Open game** and **Stop** buttons. The phone remote has the same list with Stop buttons.
- **Pokémon Automation hunts are tracked.** ShinyForge follows Pokémon Automation's log: the program, its game and its numbers (encounters, resets, eggs hatched...) go into that game's hunt profile. A shiny it finds sends ShinyForge's notification, finishes the hunt and saves a shiny clip from the game's capture source, even when the game's page isn't open.
- **My PC controller also controls the 3DS**, an on/off on Home for the 3DS controller window's PC controller.
- **Optimization check.** ShinyForge asks once, before it runs anything, whether it may check how your PC can be optimized. With a yes it encodes the same 8 seconds of full-HD test video on your processor and on your graphics card (about half a minute, nothing saved) and uses the graphics card for shiny clips and recordings only if it keeps up with real time and needs at most half the processor time, then looks at how busy your processor is. Settings > Performance shows the numbers it measured. The result is remembered, so the test runs only once; ShinyForge asks again only when a new version adds a new check. Run it again any time with **Check my PC for optimizations** in Settings > Performance.
- **A warning when your processor is busy.** When your PC's processor stays at 75% or more for a minute, Home shows a warning with ShinyForge's share, the busiest other programs and how to lower it (at 90% it also plays a sound). Turn it off with **Warn me when the processor is busy** in Settings > Performance.

### Changed
- **Shiny clips use far less processor.** A shiny-clip buffer used about half of a 12-core processor; it now uses about 6%. The console frame picture is read once instead of 30 times a second, the buffer records 30 pictures a second with faster scaling, and the graphics card encodes the video when it can (NVIDIA NVENC, Intel Quick Sync or AMD AMF; turn it off with **Encode videos on the graphics card**). Full recordings use the graphics card too and keep 60 pictures a second. If the graphics card's encoder fails, ShinyForge goes back to the processor by itself.
- The 3DS controller window leaves your PC controller alone whenever ShinyForge's emulator is open (also one left open from before), so playing a Game Boy, GBA or DS game never presses buttons on the 3DS.
- The phone remote's buttons stay with the hunt that is still running when another hunt ends.

### Fixed
- Pokémon Automation's shinies weren't seen in logs whose lines start with the date (Pokémon Automation 0.71.6 and newer).

## 3.2.2

### Changed
- **A shiny Partner Cap Pikachu is shown in its summary before the shiny clip is saved.** When the gift is shiny, the bot finishes the deliveryman's talk, opens the menu, POKÉMON and the Pikachu's summary page, so the clip shows it in its shiny colours with the star (it used to end on "You received Pikachu!"). Nothing is saved; save the game yourself as before.

## 3.2.1

### Added
- **Shiny hunt the Partner Cap Pikachu in Ultra Sun / Ultra Moon.** The Hunt tab of both games has a new **Partner Cap Pikachu (QR code gift)** part with the QR code from the *I Choose You!* movie (all four regions), the steps to set the game up, and a **Start** button. The 3DS bot presses A at the deliveryman (the man in the orange uniform who brings the gift), reads the Pikachu from the party the game is playing with and soft resets until it's shiny. It waits through the title screen after each reset, then stops and tells you to save. Before it starts it checks the game, that your party has room, and your trainer shiny value (the gift's shiny lock blocks TSV 1009).

### Fixed
- **3DS recordings and shiny clips stuttered (about 3 pictures a second).** Recording both 3DS Capture windows in one FFmpeg only got a few new pictures a second, though each window alone gives 30. Each screen is now grabbed by an FFmpeg of its own and handed to the recording, so recordings and shiny clips of 3DS games play smoothly with both screens.
- **Start recording failed with "The value cannot be an empty string"** when recordings go to the game's own Recordings folder (the default). The recording now starts in the folder shown on the Record tab.

## 3.2.0

### Added
- **Play the Game Boy, Game Boy Advance and DS games in ShinyForge, with RetroAchievements.** Every Gen 1-5 game has a new **Play** tab: Red to Crystal, Ruby to LeafGreen and Diamond to White 2. It plays your own ROM with your own save in ShinyForge's emulator, RetroArch 1.22.2, the emulator RetroAchievements recommends. It uses the Gambatte core for Game Boy, mGBA for Game Boy Advance and melonDS DS for DS (no DS BIOS needed). ShinyForge downloads RetroArch from libretro's server the first time you press **Play** (about 200 MB), and each console's core (a few MB) the first time you play that console.
  - **Find my ROM** and **Find my save** look in the folders you used before, your ROMs folders, the game's save folders, Downloads, Documents and Desktop. Or choose the files yourself. A ROM must be that game (read from its header), and a save must be that game's: a Ruby save goes in Sapphire, but an Emerald save doesn't go in Ruby and a Black save doesn't go in Black 2. ShinyForge remembers both files and where you found them.
  - Your save is loaded into the game. When you close the emulator, the game's progress is copied back into your save file in that file's own format: a 3DS Virtual Console `sav.dat` keeps its extra 16 bytes and a DeSmuME `.dsv` keeps its footer. A backup is kept every time (**Save backups**). A save that isn't a readable Pokémon save is never written over yours. If ShinyForge is closed while you're still playing, the progress goes into your save the next time you press **Play**.
  - **Sign in** with your RetroAchievements account. Your password goes to RetroAchievements once, and ShinyForge keeps only the login token it gives back. The emulator plays signed in to that account, in hardcore mode unless you untick it. If the token stops working, you're asked to sign in again. New unlocks pop up as soon as the emulator closes. The Achievements page has a **Play in ShinyForge** button for these games.
  - **A "ROM and save" folder** in each Gen 1-5 game's folder (ShinyForge Games\Pokemon <game>\ROM and save). Put the ROM and save there and **Find** picks them up first; **Start a new game** makes its save there too. ShinyForge's achievements and collection read the save from there as well. No converting is needed: the emulator's save is the same save memory a `.sav` holds, and ShinyForge copies it in and out by itself.
  - **Controllers.** Xbox, PlayStation, Switch Pro, 8BitDo and most other pads work in the emulator; RetroArch sets them up by itself, laid out like the real console. L3 + R3 opens RetroArch's menu. On DS games the right stick moves a touch pointer and R3 taps.
- **Play the 3DS games with a PC controller.** The 3DS controller window (Console tools) now takes input from an Xbox controller or any controller that works as one, even while 3DS Capture is in front. It goes through ShinyForge Link when that's running, else Rosalina. The left stick is the circle pad, the right stick the C-stick, the triggers ZL / ZR, and Guide (or both sticks pressed) HOME. Turn it off with **Play with my PC controller**.
- **3DS achievements from the game on your 3DS.** A 3DS game that's running on your 3DS is now read live through ShinyForge Link (party and boxes), so a Pokémon you just caught counts before you copy the save to the PC. With a save on the PC too, the live Pokémon are combined with the save's badges, money, bag and Pokédex. This happens only while no 3DS bot, the controller window or the inspector is using the Link.
- **RetroAchievements progress in the Achievements list.** Gen 1-5 games show achievements earned of total, points earned of possible points and a progress bar, like the Gen 6-9 sets, with a RetroAchievements total in the header. The numbers are kept between runs and refresh in the background.

- **Switch prod.keys in Settings → Folders.** Choose your Switch's prod.keys once there and the trade bot and pokeldn both use it. The line under it says whether the file holds every key pokeldn needs. Only the path is kept; the file is never copied or uploaded.

### Fixed
- **The event trade bot's board sessions stopped right after starting ("pokeldn's trade host keeps stopping").** ShinyForge ran pokeldn's trade host without telling it where prod.keys is, so it looked only in pokeldn's default place. The trade bot now hands pokeldn the prod.keys chosen in ShinyForge (or the one pokeldn's own app was given), and says so before starting if none is set or the file lacks a key.
- **The shiny clip was lost if you left the game page during an SOS chain.** The SOS chain carries on after you leave its game's page, but leaving the page stopped the shiny-clip buffer without saying so. The buffer now runs until the chain ends. If a shiny is found and no clip can be saved, the log and the status line now say why.

## 3.1.2

### Added
- **Where to find it.** A new **Where to find it** button on every game's Hunt tab (and next to the Pokémon box in **Hunt options / Stop targets**) opens a window with two drop-downs: the Pokémon this game has, then every place to get it in **that game / version** - wild areas (grass, surfing, each rod, Rock Smash, SOS calls, alphas, outbreaks, weather), fixed encounters, gifts, raids, in-game trades and breeding, with levels. When only a pre-evolution lives there it says "catch Poltchageist and evolve it". It comes from PKHeX's encounter data; events are left out because you can't walk to them. Your first stop target is shown first.

### Fixed
- **The SOS bot kept False Swiping instead of using Adrenaline Orbs.** On Sun the battle menu shows for a moment after an item is used, before the turn plays out. The bot took it for the next turn and tapped BAG mid-turn, which did nothing, and that one miss turned the Orbs off for the rest of the run. Now the bot waits for the turn to start after using an item. False Swipe is now only used on a caller that isn't at 1 HP: when it has healed, which the bot sees on its HP bar every turn. A missed Orb is tried again instead. If the Bag is searched 3 times in a row without finding an Orb (and the Bag in memory shows none), the chain stops and tells you you're out of Orbs. It also stops if the Bag won't open 6 times in a row.

## 3.1.1

### Added
- **3DS Capture opens by itself.** Opening a 3DS game's page opens 3DS Capture when it's installed and the capture board is plugged in; starting a 3DS hunt or opening the SOS hunt window opens it too. Turn it off in Settings → Programs.
- **3DS capture boards with the FT600 chip (USB 0403:601E) are recognised.** ShinyForge thought no board was plugged in, so it asked you to plug it in before an SOS chain or 3DS Capture.
- **The SOS hunt window.** **Open SOS hunt** on a Gen 7 game's Hunt tab opens a window of its own for the SOS chain, kept per game:
  - **Your target**: the Pokémon (or any), shiny or not, gender, the lowest IV per stat, perfect IVs, nature and Hidden Ability. A shiny that isn't the target is knocked out like any helper unless **Stop at any shiny** is ticked (off by default).
  - **Your party** and each Pokémon's moves in the game's order (or **Fill from my 3DS**), the False Swipe Pokémon and the knock-out move.
  - **Pre-start check**: reads the battle, party, moves, PP and Bag before the first tap and lists what's fine, what to watch and what will go wrong.
  - **Live chain panel**: the chain, the odds now, sure perfect IVs, Hidden Ability chance, helpers, time per call, time running, item counts and the last Pokémon met.
  - **Item warnings**: on screen and on your phone when Adrenaline Orbs, PP items or HP items run low and when they run out.
  - **Stream overlay and phone remote**: the overlay shows the chain and its odds (plus `sos_*.txt` text files); the phone remote shows the chain and can stop it.
- **False Swipe until 1 HP.** The caller's HP bar is read after every False Swipe, and False Swipe is used on it again until it's down to 1 HP.
- **The SOS bot reads Sun and Moon screens** (checked on a real Sun). Their battle menu (red-orange FIGHT, olive BAG), the caller's HP bar and your own HP bar look different from Ultra Sun and Ultra Moon's, so the bot couldn't see the menu or tell when the caller was down to 1 HP. It also reads which Pokémon is in battle from its name on the top screen, because the game's own copy of the party doesn't say.
- **Running from wild battles works on Sun and Moon.** Their battle menu shows a blinking red arrow at the chosen button instead of making RUN glow, so the hunt bot took RUN as always chosen and pressed A on FIGHT. It now taps RUN on the touch screen.
- **The SOS bot knows who came in after a switch on Sun.** On Sun the "What will ... do?" box covers the name box, so the bot read part of that question and stopped after a good switch to Parasect. It now reads the name from the question itself. Sun's white clouds were also taken for a helper's name box; a helper now needs its dark name box.
- **The SOS bot attacks the helper on Sun.** On Sun a helper gets its own HP bar box next to the caller's, but the bot took the caller's box as "no helper" and kept False Swiping the caller while the helper hit back. It now sees the helper's box and knocks the helper out.
- **The SOS bot searches the whole Bag.** If an item isn't in the pocket it belongs in, the bot now looks through every pocket until it finds it, then remembers the pocket and row. It also knows Sun and Moon's Bag, whose pockets are along the top. It steps through each pocket one press at a time, so the last item in a pocket is never skipped: paging 7 at a time had skipped the Adrenaline Orb, the last of Sun's battle items. Checked on a real Sun: Adrenaline Orb, Max Potion, Full Restore, Hyper Potion, Max Elixir and Elixir are all found.
- **SOS hunts are named after their target.** A hunt the Hunts page started before the chain's first helper had no encounters to go by, so it stayed "Shiny hunt (Sun)". The SOS chain now gives it its target ("Geodude hunt (Sun)").
- **Full Restore on a status condition.** When the Pokémon in battle is paralysed, asleep, poisoned, burned or frozen, the SOS bot uses a Full Restore on it the next turn (Sun, Moon, Ultra Sun and Ultra Moon). It reads the badge on the HP box both while the turn plays out and at the battle menu.
- **Moon and Ultra Sun get the same fixes.** Everything above that was tested on a real Sun works the same on Moon, and everything tested on Ultra Moon works the same on Ultra Sun (a self-test checks that each pair uses the same Bag layout, memory map and game data).
- **No more long stalls at the battle menu.** When the Bag didn't open, the SOS bot kept searching for a Max Elixir on the battle menu for about 3 minutes a turn. It now checks that the Bag is open before searching, stops searching a pocket that doesn't scroll, and waits 5 turns before looking again for a PP item it couldn't find. Its messages also go to ShinyForge's log with times.
- **Max Potions on Sun and Moon.** The "What will ... do?" box covers your HP bar at the battle menu there, so the bot never saw low HP. It now reads the HP while the turn plays out.
- **A minimized 3DS Capture window is put back.** A minimized window gives no picture, so the 3DS bots couldn't start. ShinyForge now restores it without taking the focus.
- **The pre-start check warns when the caller can end the battle by itself** (Self-Destruct, Explosion, Memento, Teleport, Roar, Whirlwind and the like): a real Sun Geodude ended a chain with Self-Destruct on its second turn. When your Imprison Pokémon knows the same move, the warning says the caller can still use it until Imprison is in effect.
- **The SOS bot plans the hunt itself.** From your target and your party, abilities included, it picks who stays in after the Harvest set-up, the move that knocks helpers out, and whether Imprison is needed. A Pokémon with Damp is the one to keep in against a target that learns Self-Destruct or Explosion. **The plan** in the SOS hunt window shows the steps and warnings before a battle (by what the target species learns). When the hunt starts, the bot reads the caller in battle (its level, moves and ability) and works the plan out again. The False Swipe Pokémon, its knock-out move and the Imprison Pokémon can be left on **Auto** (the new default) or picked by hand.
- **Abilities in the SOS party.** The party has an Ability column, filled by Fill from my 3DS. Sleep and other status moves are never used on the caller (a caller with a status condition doesn't call for help), and Effect Spore, Static, Flame Body, Poison Point, Rough Skin, Iron Barbs and a Rocky Helmet on the Pokémon facing the caller get a warning.
- **Imprison.** If a party Pokémon knows Imprison, then once the caller is at 1 HP the bot switches to it, uses Imprison, and knocks out helpers with its other moves (one after another as their PP runs low, then a Max Elixir). If the caller isn't at 1 HP any more, the False Swipe Pokémon comes back to False Swipe it first. Pick the Pokémon and its knock-out moves in the SOS hunt window.
- **Fill from my 3DS gets your party's real order**, also in the middle of a battle after a switch (checked on a real Sun). During a battle the game reorders its party with the Pokémon in battle first; the order from the start of the battle is used instead. The pre-start check and the bot use the real order too, and the battle's order to tell which Pokémon is in battle (so a restart mid-battle skips the set-up correctly).
- **Item counts on Sun and Moon.** The Bag is now found in Sun / Moon's memory (checked on a real Sun), and a key item kept with no count no longer stops it being read.
- **Safer knock-out moves.** Moves that would hit the caller too (Surf, Earthquake, Rock Slide...) or faint your Pokémon (Explosion...) are refused as knock-out moves, in the pre-start check and before the chain starts.

## 3.1.0

### Added
- **SOS chaining for Sun, Moon, Ultra Sun and Ultra Moon.** On a Gen 7 game's Hunt tab, **Start SOS chain** keeps an SOS chain going until a shiny appears: the Harvest set-up (Skill Swap, Bestow a Leppa Berry, switch to the False Swipe Pokémon), False Swipe on the caller, an Adrenaline Orb on turns no helper comes, and every helper knocked out - never the caller. It uses Max Elixirs / Elixirs when PP runs low and a Max Potion when the Pokémon in battle drops to half HP, reconnects by itself if the 3DS drops off the WiFi, and has no chain limit (it counts on past the game's 255). A shiny in any spot stops it with the game left in the battle. Needs ShinyForge Link and 3DS Capture. Every Pokémon met goes to `3ds_sos_chain.csv` and counts in Statistics.
- **Open the shiny clips folder** in Settings → Shiny clips: opens the folder of the game that has clips, or lets you pick when several do.
- **Keep your own Pokémon Automation.** A copy you built or patched yourself is no longer offered the official update, which would undo your changes: put a file named `ShinyForge-keep-this-version.txt` next to its `SerialPrograms-Windows.cmd`. Its row in Tools & Updates says the update is skipped; delete the file to get update offers again.

### Fixed
- **The Hunts page sees every running hunt.** The SOS chain, the 3DS hunt and Pokémon Automation programs now show as **● hunting now** (with the bot's name) and their hunt timer runs; the SOS chain's encounters count with the game's other encounters.
- **A shiny finishes the hunt by itself** for the SOS chain and for Pokémon Automation (read from its log) too - before, you had to press Found it.
- The SOS chain now saves a **shiny clip** (its clip buffer was never started).
- A 3DS battle's move list was sometimes taken for the command menu behind it.

## 3.0.1

### Added
- **Pictures in the User Guide.** Every main part of the guide shows the screen it talks about, with a short caption, so you can follow along by looking. Click a picture to see it full size.
- **Search the guide.** A search box at the top of the guide (press **/**) shows the matching parts as you type, even with a typo or a different word for the same thing.
- **Ask the guide a question.** Type a question in your own words, like "how do I get a notification on my phone?", and press **Enter** to jump straight to the answer. A small language model runs in your browser to understand it: it's downloaded once from Hugging Face (about 25 MB, needs the internet) and what you type never leaves your PC. Without the internet the search still finds matching words.

### Changed
- The User Guide is up to date with 3.0's layout everywhere: where the WiFi fix, 3DS controller, Pokémon inspector, backups, portable copy and Test connection are now.
- New pictures on the GitHub page.

### Fixed
- On a fresh install the Hunts page said a game had no bot until its bot had written its first log.
- Opening Achievements from inside ShinyForge didn't highlight it in the sidebar.

## 3.0.0

A new, cleaner look for the whole program. Everything ShinyForge did before still works the same way - it's only easier to find.

### Changed
- **New look.** A new dark colour scheme, flat buttons with clear icons, and the same spacing, headings and outlines everywhere.
- **Sidebar.** Home, Games, Hunts, DexTracker, Achievements, Guide, Tools & Updates and Settings are always on the left. A green box at its bottom lists what's running (hunts with their encounter counts, recordings, bots). On a narrow window it shows only the icons.
- **Home page.** ShinyForge starts on Home: what's running now, the games you opened last, and the system check and updates at a glance.
- **One games list.** Switch and 3DS games are in one list with filters (All, Nintendo Switch, 3DS and older, With a bot) and a search box; the filter you chose is remembered. No more choosing a console first, and the console's IP address is asked only the first time something needs it.
- **Tabbed game pages.** A slim header (name, console, generation, the game's Pokémon and **Open Pokédex**) over five tabs: **Hunt**, **Record**, **Collection**, **Saves** and **Console tools**. Each tab has one row of main buttons; the ones you need now and then (statistics, shiny clips, hunts, the encounter viewer...) are under **More**. A hunt or recording keeps running while you switch tabs, and each game remembers its last tab while ShinyForge is open.
- **Console tools tab.** sys-botbase, Pokémon Automation, the WiFi fix, the trade bot and the Pokémon inspector (Switch), or the 3DS controller (3DS), each as a row saying what it does.
- **Tools & Updates, Settings, Hunts and the system check are pages** in the main window instead of separate windows. Tools & Updates lists the updates waiting first, then the programs (missing ones at the top); the sidebar shows how many updates wait.
- **Settings in sections, saved as you change them.** Consoles, Folders, Programs, Updates, Notifications, Backups, Shiny clips, Stream & phone and Portable copy. There's no Save button: every change is saved by itself (a typed box when you leave it or press Enter). Program and folder boxes have a Browse button.
- **Hunts page.** Your hunts on the left (active, paused, finished) and the chosen one on the right with its hunting time, encounters and start date. From a game's Hunt tab it opens in its own window so the game keeps running.
- **Every tool window matches.** The trade bot, HOME Box Sorter, encounter viewer, statistics, pokeldn, FullDex, mGBA, 3DS controller, inspector, backups and the others start with the same title strip and use the same button bars.
- **User guide rewritten** for the new layout.

### Fixed
- The hunts list showed garbled characters ("â€¢" instead of "•", "PokÃ©mon").
- The encounter viewer's sound-alert row was cut off on a small window.
- Messages that pointed to the old page boxes ("Shiny Hunt card", "Pokémon HOME card") now name the right tab.

## 2.7.4

### Added
- **ShinyForge's own event cards for everyone.** Events that aren't in Project Pokémon's Event Gallery can be shared from the `events` folder of ShinyForge's GitHub page. Every user's Trade bot gets them with the update checks (at start and every hour) and **Check for event file updates**, in a **ShinyForge Events** folder inside each game's event folder (the card type decides the game). Only new or changed cards are downloaded, cards removed from GitHub are removed again, and your own cards are never touched.
- **PKHeX nightly builds (optional, off by default).** Settings → Updates → **Use PKHeX nightly builds (untested)** uses PKHeX's newest code from its GitHub page instead of its tested releases, so brand-new events are known a few days sooner. A GitHub workflow builds it every 6 hours; each build is checked against ShinyForge (like a PKHeX release) before it's used from the next start, a build that breaks something is skipped, and turning the setting off goes back to the built-in PKHeX at the next start.

## 2.7.3

### Changed
- **PKHeX library updated to 26.12.2.** Most of the newer Legends: Z-A event cards (Audino, Shiny Xerneas, Spewpa, Vivillon...) can now be made legal, so the trade bot offers 25 of the 28 Z-A cards instead of 6. Scarlet/Violet's Happy Birthday Fidough is legal again too; no other game loses any.

## 2.7.2

### Added
- **The Pokémon inspector fills the Collection Tracker and DexTracker.** Pokémon the inspector looked at - Switch trades (board and online) and the 3DS **Read my Pokémon** - are added to the game's tracker spreadsheet (In Box, OT, Shiny) and DexTracker (National, Shiny, Form and the game's Pokédex) automatically after every Read my Pokémon and when an inspection is stopped. **Sync now** and **Open Pokédex in DexTracker** use the game's Inspected Pokémon folder too, next to the save (a Pokémon in both counts once), or on its own when there's no save. As always, only empty slots / N cells are filled.
- **Every inspection asks your trainer name** for the game (Switch and 3DS), pre-filled with the one you typed last. Pokémon with that original trainer get OT = Y in the Collection Tracker; the others still get In Box = Y but OT = N. DexTracker keeps every Pokémon whatever its OT.
- **A different trainer name is a different player / save file**: the first name typed for a game keeps its Pokémon in Inspected Pokémon, any other name (capitals count: "dom" isn't "Dom") gets a folder of its own inside it. ShinyForge asks before taking a new name, and the trackers read the folder of the name typed last.
- **Inspected Pokémon are sorted into folders**: event / distribution Pokémon (shiny or not) go in **Event**, your own shiny ones in **Shiny**, another trainer's in a folder named after their OT (**Fred**), and another trainer's shiny ones in **Shiny\Fred**. Each folder keeps its own Reports folder. Copies saved before are moved into place (report included) the next time you inspect that game.

## 2.7.1

### Changed
- **3DS Pokémon inspector: Read my Pokémon saves them all.** Every Pokémon it reads from the party and boxes gets its copy and report in the game's Inspected Pokémon folder right away - no need to click each one. Reading again only rewrites the Pokémon that changed (levelled up, evolved...); the ones already saved unchanged are left alone. Clicking one just shows its report.

## 2.7.0

### Added
- **Pokémon inspector for 3DS games (X / Y, ORAS, Sun / Moon, Ultra Sun / Ultra Moon).** A **Pokémon inspector** button on those games' pages (next to 3DS controller). **One 3DS, no trade:** with the game running and ShinyForge Link on, **Read my Pokémon** reads your party and every box straight from the game and lists them - click one for the full report (legal or not, form, size, IVs, origin, ribbons...). ShinyForge finds the boxes in the game's memory (known spots first, otherwise a quick search near the trainer data, remembered afterwards) and the party next to the trainer data. Checked on a real 3DS with Ultra Moon (6 party + 267 boxed Pokémon in about 5 seconds); the other games use the same search.
- **Two 3DS, someone else's Pokémon (optional):** tick *Another player's 3DS* - their 3DS Link Trades with yours over local wireless, picks a Pokémon, and ShinyForge reads it from your 3DS's memory; back out and nothing is traded. The first time it learns where the game keeps the offered Pokémon (two scans of its memory) and remembers it; **Learn again** redoes that.

## 2.6.3

### Changed
- **Pokémon inspector keeps only the newest look at each Pokémon.** Looking at a Pokémon again replaces its older copy and report in the game's Inspected Pokémon folder, even when it has evolved since or was saved under another file type (same encryption constant and PID). Moving an older version's inspected Pokémon follows the same rule.

## 2.6.2

### Changed
- **One folder per game.** Everything ShinyForge keeps for a game is now in that game's folder in the games folder (`Documents\ShinyForge\ShinyForge Games\Pokemon Brilliant Diamond`...): Save files, Save backups (Checkpoint), HOME exports, Received Pokémon, Inspected Pokémon, Pokédex trade, Recordings, Shiny clips and Collection tracker. After the update ShinyForge offers once to move your files there: nothing is deleted or overwritten, the settings follow the files, and every move is listed in `Moved files.txt`. Settings → Paths → **Games folder** moves the whole folder.
- **Pokémon files are named the way PKHeX exports them** (`0118 - Goldeen - 252807DBF5D5.pb8`): the inspector's copies (reports in `Reports`) and the trade bot's received Pokémon. The same Pokémon isn't copied twice. The inspector's **Open folder** opens the game's Inspected Pokémon folder.
- **Pokémon inspector:** the window says per game whether the report follows the box cursor (Legends: Z-A, Legends: Arceus) or shows each Pokémon you pick (the other games only send a Pokémon to the other console once it's picked).

### Fixed
- Brilliant Diamond/Shining Pearl and Legends: Arceus Pokémon (.pb8/.pa8) were read as Sword/Shield ones, the same size, so the inspector called a fine BD/SP Pokémon NOT legal; the trade bot's received files and the Pokédex trade read them the same way.

## 2.6.1

### Changed
- **Pokémon inspector: look without trading through the board.** Pick the Pokémon on the console's trade screen and its report shows up right away (pokeldn's *save shown*), then press B to back out - nothing is traded, so nothing changes and nothing evolves (in 2.6.0 a Pumpkaboo looked at in Legends: Z-A came back and evolved into Gourgeist). Several Pokémon can be looked at in one go. Confirming a trade anyway still works the old way: the stand-in, then the trade back.

## 2.6.0

### Added
- **Pokémon inspector.** A new **Pokémon inspector** button next to **Trade bot** on the Switch game pages. Trade a Pokémon to ShinyForge and it shows everything PKHeX knows about it, then gives it back unchanged: whether it's **legal (authentic) or not, and why**; its form and what the form means (**Antique or Phony** Sinistea / Polteageist, Artisan or Counterfeit Poltchageist, Alcremie's **cream and sweet**, Pumpkaboo / Gourgeist's **size**, Minior's core colour, Vivillon's pattern...); its **size** (height and weight class XXXS to XXXL, metres and kilograms, the Jumbo / Mini scale); IVs with Hyper Training, EVs, nature and mint, ability slot, moves, star or square shiny, PID / EC, OT and IDs, where and when it was met, origin game, ribbons and marks, and memories. Through the ESP32 board (local wireless) it's a touch trade: the board offers a stand-in, the player trades theirs, then trades the stand-in back to get their own Pokémon back byte for byte. Online (sys-botbase) nothing is traded at all: ShinyForge reads the offered Pokémon from the trade screen and leaves the trade. Works in every game the trade bot trades in; 3DS games can't be traded, so **Open a file...** shows the same report for any PKHeX file. A copy and the report as text are kept in Event Trades\Inspected.

## 2.5.6

### Fixed
- **The hunt always names the game being hunted.** Sword / Shield (and FireRed / LeafGreen, Let's Go Pikachu / Eevee, BD / SP) share one bot and so one active hunt. Starting the bot in Sword after a hunt had begun in Shield kept showing "Shiny hunt (Shield)", and that hunt's timer stopped counting. Now the game that is really being hunted takes over: the other game's hunt is paused, and that game's own paused hunt continues (or a new one starts from its encounter log). A game's page no longer shows the other game's hunt as its own: it says the bot's active hunt is in the other game.

## 2.5.5

### Added
- **ldn_mitm for Atmosphère 1.12.3.** The WiFi fix (ldn_mitm) now installs on Switches updated to Atmosphère 1.12.3 (firmware 23.6.0 support). ShinyForge's own build, made from ldn_mitm's source with Atmosphère 1.12.3's libraries and the same HID fix as the 1.12.2 build.

## 2.5.4

### Added
- **WiFi fix button for Sword / Shield and BD/SP.** These games' local wireless drops the Switch's WiFi (and sys-botbase). Their game pages now have a **WiFi fix (ldn_mitm)** button next to sys-botbase: it explains the problem, shows whether ldn_mitm is installed (**Check my Switch** reads it from the SD card), installs or updates it, and says how to turn it off for local trades - no more digging through the sys-botbase window.

## 2.5.3

### Fixed
- **Pokémon Automation finds ESP32-S3 boards plugged into their COM socket.** Before opening Pokémon Automation, ShinyForge checks that a controller board is plugged in, and it only knew the older CH340 USB chip. ESP32-S3 DevKits' COM socket uses a CH343, so ShinyForge said no controller was found although the board was there on its COM port. Every WCH (CH340 / CH343 / CH9102) and Silicon Labs (CP210x) USB-serial chip now counts, the same as for the HOME Box Sorter.

## 2.5.2

### Added
- **An on/off switch for ldn_mitm.** ldn_mitm works for every game, so while it runs, local wireless trades and battles with a nearby Switch that doesn't run it don't find each other. **Install ldn_mitm** now also installs ldn_mitm's own on/off overlay and Homebrew Menu app (from the same build), plus an overlay menu if the SD card has none: nx-ovlloader 2.0.4 and Ultrahand Overlay 2.6.5's menu (not its system audio patches). A Tesla or Ultrahand menu that's already there is kept; half of one (a menu without its loader) is backed up before it's replaced. Press ZL + ZR + D-Pad Down in any game, open ldnmitm_config and switch it off to trade locally; it's on again after a restart.

## 2.5.1

### Fixed
- **The encounter bot no longer gets stuck pressing buttons that do nothing.** If attaching the Switch's virtual controller fails, sys-botbase-cpp still treats it as attached and ignores every press (it only notes it in its log on the SD card). On a real Switch the Max Lair bot pressed A at the lair lady for 10 minutes with nothing happening. The bot now waits a second after detaching the controller before the next press attaches a new one, and a bot that keeps pressing without logging anything for 3 minutes gets its controller attached again.
- **All the buttons show in the sys-botbase window.** Dialog buttons that don't fit on one line now wrap onto a second one; "Use USB" and "Restore previous sys-botbase" were cut off.
- **ShinyForge's log is kept small.** It was never trimmed and could grow to hundreds of MB; past 10 MB it now keeps its last 2 MB at start.
- **No more "Background error" every few minutes** when a device didn't answer in time: a connection attempt ShinyForge had given up on was later reported as an unexpected error.

## 2.5.0

### Added
- **Built-in encounter bot (Let's Go, Sword/Shield, BD/SP).** Every bot of Sys-EncounterBot.NET now runs inside ShinyForge over sys-botbase (WiFi or USB), with no SysBot.exe window. Let's Go: Encounter bot and Overworld scan. Sword/Shield: Encounter bot (soft resets, lines, dogs, birds, Keldeo, Max Lair with Edit Lair Path, fossils, eggs, live stats) and Overworld scan. BD/SP: the RNG tool. **Bot settings** shows every setting with its description (taken over from your SysBot.exe the first time). Finds stop the bot, count in the hunt profile, send alerts and save shiny clips. Tested on a real Switch: Max Lair set to Heatran gives Heatran as the final boss of every adventure.
- **Install ldn_mitm (sys-botbase button).** Sword/Shield and BD/SP switch the Switch to local wireless (the "L" by the WiFi icon), which took the home WiFi and sys-botbase down. ShinyForge reads your Atmosphère version from the SD card and installs the matching ldn_mitm: the official release for Atmosphère 1.9.1-1.11.1, or ShinyForge's own build for Atmosphère 1.12.2 (firmware 23.5.0). Other versions are refused, because a mismatched one can stop the Switch from booting.
- **Rare forms in the Encounter viewer.** Tandemaus and Dunsparce now show which form they will evolve into (Maushold Family of Three / Three-Segment Dudunsparce when the encryption constant is divisible by 100), and Maushold / Dudunsparce show their form. The "Rare form" alert covers them too.

### Fixed
- **The encounter bot reconnects by itself** when the Switch resets the connection (Sword/Shield do as a Max Lair adventure ends and the next one starts).
- **Achievements no longer read the Switch while the encounter bot runs** (sys-botbase-cpp serves one connection at a time).
- **Creating folders over the Switch's FTP app works** (ftpd answers 250, which ShinyForge treated as an error).

## 2.4.1

### Added
- **Maushold / Dudunsparce prediction (Received Pokémon).** A Tandemaus or Dunsparce now shows which form it will evolve into: Maushold Family of Three or Family of Four, Dudunsparce Three-Segment or Two-Segment. It is decided when the Pokémon is caught (its encryption constant: divisible by 100 = the rare 1-in-100 form) and nothing changes it later.

## 2.4.0

### Added
- **Received Pokémon details (Trade bot).** The **Received Pokémon** button now opens a window listing every Pokémon players traded to the bot. Pick one to see everything that decides where it goes in Pokémon HOME: species and National Dex number, form, gender, shiny (star or square), types, Tera Type, Gigantamax, Alpha, size, origin game and origin mark, event, OT, ball, HOME tracker and PKHeX's legality check, plus level, nature, ability, item, moves, IVs and EVs. **Where it goes in Pokémon HOME** names the exact box, row and column of its spot in the living dex set up in the HOME Box Sorter (style, starting box, shiny dex), its place in National Dex order, and sort notes (shiny, other form, gender difference, G-Max, event, GO). The HOME picture comes from Pokémon Automation's sprites. **Open a file...** shows any PKHeX Pokémon file the same way.
- **Details as each Pokémon arrives.** With "Show each Pokémon's details as it arrives" ticked (on by default), the window opens during a trade and shows each new Pokémon the moment it is saved.

### Changed
- **Received Pokémon are named and sorted by game.** Each Pokémon traded to the bot is saved in a folder for the game the trade happened in (`Received\Pokémon Violet`, `Received\Pokémon Shield`...) and named after the Pokémon (`Pikachu.pk9`, `Shiny Vulpix (Alola).pk9`, `Pikachu (2).pk9` for the next one) instead of a date or pokeldn's session name. Files saved by earlier versions are sorted into the game folders under their Pokémon's names the next time the window opens or a board trade starts (for Scarlet/Violet and the other pairs, the game the Trade bot is set to decides).

## 2.3.8

### Fixed
- **HOME box names are read correctly (Reset box names / Name boxes by contents).** A box's name is now read with the cursor on the name itself. Before, the cursor sat on the first Pokémon and HOME's "Name (Lv. N)" label covered the name, so every box was typed again even when its name was already right; now a box that already has the right name is skipped in a few seconds.
- **Renames that worked are no longer cancelled.** The check of what was typed on the Switch keyboard now copes with how Windows' text recognition reads it: thin 1s read as I or l, 0 read as O, a space inside the number, and the word "HOME" dropped (boxes ending in 7). A real typo is still refused: the keyboard's own count of characters must match.
- **A rename never presses A on a Pokémon.** A is pressed only when the cursor is seen on the box name. If the keyboard doesn't open, ShinyForge backs out with B (X opens List View in the boxes), and an open Pokémon menu (Move / Check Summary / ...) is now recognised and closed.
- **Starting with the cursor on a box name works.** The box-name tools leave the cursor back in the grid when they finish, and the HOME Sorter steps down into the grid first when a run starts on the box name.
- **Box numbers with 1s and 0s are recognised** ("HOME 101", "HOME 110"), and a name read before HOME has drawn it is read again.

## 2.3.7

### Added
- **Name boxes by contents (HOME Box Sorter).** A new button reads each box and names it after what's in it: the species ("Pikachu", "Shiny Pikachu") or the National Dex numbers it holds ("25-151"), and "HOME n" for an empty box - for the boxes the chosen program works on, or all of HOME. Nothing is moved.
- **Reset box names (HOME Box Sorter).** A new button renames every box in HOME, full or empty, back to its default name "HOME n" (n = the box number), like Rename empty boxes does for empty ones.
- **Received Pokémon button (Trade bot).** Opens the folder where the Pokémon players trade to the bot are saved as PKHeX files (`Documents\ShinyForge\Event Trades\Received`), for online trades and trades through the board alike.

## 2.3.6

### Added
- **Missing parts the tools need are found and fixed.** At every start (also with update checks turned off), with every update check and after every update, ShinyForge checks what the outside programs need besides their program file: the Python hunter's packages and files, the Visual C++ runtime (Pokémon Automation), Pokémon Automation's program and Resources folder, .NET Framework 4.7 (SysBot), pokeldn's files and radio firmware, the 3DS capture board's FTDI driver and Windows' text recognition (HOME sorter). Your own files are repaired at once without asking (pip packages, missing hunter files copied in without replacing yours, pokeldn downloaded again); the rest shows in the banner as missing parts and is fixed by **Install all updates**.

## 2.3.5

### Added
- **Event files download and update by themselves.** ShinyForge now downloads Project Pokémon's Event Gallery (from Project Pokémon's own GitHub page, github.com/projectpokemon/EventsGallery - about 25 MB) into the Event Files folder and sorts it into one folder per game. The update checks at start and every hour look for a newer gallery and update the folder, so every computer gets the newest event Pokémon without a ShinyForge update. Cards you added yourself are never removed or replaced. The Trade bot shows which gallery you have, with **Check for event file updates** and **Open folder** buttons, and its list refreshes after an update.

## 2.3.4

### Added
- **Event Files folder (Trade bot).** Settings → Paths → **Event files folder**: wonder cards in it (for example Project Pokémon's Event Gallery, one folder per game such as "Pokemon Scarlet & Violet") are given out under **Event Pokémon** next to PKHeX's own event database. PKHeX reads them like its "mgdb" folder, so its legality check knows them. A card PKHeX already has isn't listed twice (PKHeX's copy keeps its language lock), folders starting with "_" (unreleased / debug cards) are skipped, and a card PKHeX can't make legal is never traded. The folder is read when ShinyForge starts.

## 2.3.3

### Changed
- The Trade bot shows the turbo controller tip under the Pokédex trade: a full Pokédex trade is hundreds of trades, and a turbo controller (hold A with turbo on) presses A through the trade screens for the player.

## 2.3.2

### Added
- **Every form and gender in the Pokédex trade (Trade bot).** A new tick box under the Pokédex trade gives one of every form the RoCs-PC folders have (regional forms, Unown, Vivillon...) and both male and female where the folder has both, in National Dex order - for example 878 for Violet instead of 728 species.
- **Chosen Pokémon (Trade bot).** Pick exactly which Pokémon to trade from a searchable list of everything the game's RoCs-PC folders hold (every species, form, gender and shiny). The player keeps them, one per trade - or tick **Trade each one back for the next** to run it like the Pokédex trade, with the player's own Pokémon back at the end. Ticks are saved per game.

### Tip
- **Use a turbo controller for the full Pokédex trade on Switch games.** A whole-Pokédex run is hundreds of trades, and each one needs the player to press A through the trade screens. Holding A on a controller with turbo (or setting A to turbo) presses it for them, so they don't have to press it by hand for every trade.

### Changed
- A Pokédex-style run remembers which list it gives and is only carried on with the same one; the window warns when the list chosen now is another one.
- Giveaway names in the trade bot show the form and gender ("Raichu (Alola) ♀").

## 2.3.1

### Added
- **A save folder for every game.** `Documents\ShinyForge\Pokemon Game Save files` (portable: next to ShinyForge.exe) holds one folder per game, named after the game and the kind of save that goes in it: `Pokemon Scarlet (Switch save)`, `Pokemon X (3DS save)`, `Pokemon HeartGold (DS .sav)`, `Pokemon FireRed (GBA .sav)`, `Pokemon Crystal (Game Boy Color .sav)`... Drop a save there and the game's page, Collection Tracker, automatic monitoring, achievements and the HOME sorter find it, with no folder to set. The game folder you chose before still works: both are searched and the newest save is used. Move the whole folder in Settings → Paths → **Game save files folder**; **Open save folder** on the Pokémon HOME card opens the game's folder.
- **Open in PKHeX** adds the game's save folder to PKHeX's own save folder list, so PKHeX's Open dialog finds the saves there too.

## 2.3.0

### Added
- **Pokédex trade (Trade bot).** Fills one player's Pokédex. The player trades the Pokémon in their box 1 slot 1, then gets one of every species the game has, in National Dex order, from the game's RoCs-PC folders (one legal Pokémon per species). They trade each one straight back for the next, and their own Pokémon goes back only after the last species. Progress is saved per game, so a stopped run carries on where it was; **Start over (new player)** begins a fresh one. Through the ESP32 board the console searches again every 100 trades.
- **Giveaways (Trade bot).** Give away random Pokémon from your RoCs-PC (RoC's PC) collection, from the chosen game's folders, instead of event Pokémon. Only files PKHeX calls legal go out. ShinyForge finds an unzipped RoCs-PC folder by itself, or you choose it.
- **Touch trades (Trade bot).** After each trade the bot offers the player's Pokémon back: trade again to get it back, or leave and keep what the bot gave. A Pokémon that evolves by trade comes back evolved. Online, the bot's own game evolves it, following PKHeX's evolution data (held items, Everstone, Karrablast and Shelmet). Through the board it evolves on the player's screen, using pokeldn's trade back.
- **Encounter viewer.** A new button on every game's Shiny Hunt card opens a window that reads the wild Pokémon live from the game's memory and shows everything about it: species and form, shiny, gender, level, nature, ability, IVs, EVs, stats, moves, Tera Type, alpha, marks, size and more. It is made for spotting **Antique** Sinistea / Polteageist (Sword/Shield) and **Artisan** Poltchageist / Sinistcha (Scarlet/Violet), which get a green line and an alert sound.
  - Switch: FireRed/LeafGreen, Let's Go, Sword/Shield (battle + Pokémon walking on the map), BD/SP, Legends: Arceus (battle + nearby), Scarlet/Violet (every Pokémon spawned around you, with its form - the game refreshes that list on every save, and with Auto Save on it saves after every battle; **Save & read the map** saves now. The Pokémon you're battling is one of them; Scarlet/Violet's battle Pokémon itself isn't read, because on 4.0.0 the game keeps it somewhere new in every battle). 3DS: X/Y to Ultra Sun/Ultra Moon and Virtual Console Red to Crystal.
  - Read only: it never presses anything except when you click **Save & read the map**. Watch live, a session list and sound alerts for shiny, rare form, or alpha / mark / Mini / Jumbo.
  - Legends: Z-A and DS / GBA cartridges can't be read; the button explains why.
- **SwitchProbe** (`tools/SwitchProbe`, for developers): finds and checks the memory offsets ShinyForge reads, through ShinyForge's own sys-botbase connection - Pokémon scans, pointer snapshots and offline pointer-path search across two snapshots, live chain checks, button/stick input and a keep-awake.

### Changed
- The event trade bot is now the **Trade bot** (button and window), since it gives out more than events.
- The Trade bot warns when a Link Code is set for Scarlet / Violet local trades. Those search with no code, so a console that enters one never finds the board.

### Fixed
- **Error on the Switch after the last trade through the board.** ShinyForge stopped pokeldn a few seconds after the trade, while the console was still finishing and saving, and the Switch showed a communication error. ShinyForge now waits for pokeldn to finish by itself.

## 2.2.0

### Added
- **ShinyForge Link: ShinyForge's own 3DS sysmodule.** A better InputRedirection plus Rosalina's tools, controlled from the PC over Wi-Fi (TCP 4960). Every command gets an answer, so ShinyForge knows the 3DS did it. Luma loads it from `luma/sysmodules` on the SD card (turn on Luma's **Enable loading external FIRMs and modules** once); start it after each boot with the **ShinyForge Link** app in the Homebrew Launcher. The **3DS controller** window's **Put ShinyForge Link on the SD card...** button copies both files.
  - Input is acknowledged and timed on the 3DS itself (button presses, circle pad, touch taps and new **swipes**). A Wi-Fi hiccup can't stretch a press or leave a button held, and the 3DS lets go of everything if the PC disconnects. It still goes through Rosalina's InputRedirection on the 3DS, so that has to stay on.
  - The game's memory is read and written **without pausing the game** (the debugger stops it on every read). The 3DS hunter uses this automatically when ShinyForge Link runs and falls back to the debugger otherwise.
  - New tools in the **3DS controller** window: status (Luma version, battery, Wi-Fi, running game, InputRedirection on/off), a memory viewer and editor, **frozen values**, **Action Replay cheat codes** (same code types as Rosalina's cheat engine; apply once or keep applying), the memory map and process list, the 3DS clock (read, set to the PC's time or any time), **Restart the game** (reboots straight into the running title), Reboot, Power off, and keeping the 3DS awake while ShinyForge is connected.
  - Built from `ThreeDS/` with `tools/build-3ds.sh` (devkitARM + libctru + makerom, in WSL).
- **Teach movement (3DS wild hunts).** Click **Teach movement**, walk the route yourself, then **Stop teaching**. ShinyForge only watches while you teach: it reads where your character is from the game's memory and never presses anything. The hunt then follows your exact route with the circle pad, steering back onto it as it goes (it learns how the circle pad moves your character, finds its way round anything in the way, and keeps its place on the route through every battle).
  - The route repeats until the hunt finds what you're looking for: an open route is walked there and back again, a route that ends where it started is walked round and round.

### Changed
- **The 3DS IP address is remembered** between runs, like the Switch's. Entering a new one saves it.
- **The PKHeX library updates itself quietly.** Whenever a newer PKHeX.Core is available it is downloaded, checked and used in the background, with no update notice; problems only go to the log.
- **ShinyForge Link 4.** Button presses and circle pad moves reach the game in about a quarter of a second instead of up to 1.4 seconds (the old Link could build up a backlog in Rosalina's InputRedirection), and ShinyForge keeps the 3DS's Wi-Fi from dozing while it's connected. Copy the new Link to the SD card with **Put ShinyForge Link on the SD card...**; ShinyForge says when the 3DS runs an older one.

## 2.1.4

### Added
- **The PKHeX library inside ShinyForge follows your PKHeX.** When ShinyForge sees a newer PKHeX installed, it downloads the same version of PKHeX.Core (the library that reads your saves) from NuGet by itself, checks it in the background (every part of ShinyForge must still fit it, and every save ShinyForge knows must read the same with the old and the new library), and switches to it the next time it starts. A version that doesn't fit is never used and is reported in Tools & Updates; if one still fails while ShinyForge runs, the library ShinyForge came with is put back at the next start.

### Fixed
- **A program folder you replace by hand is found again.** Deleting `PKHeX (26.10.18)` and putting `PKHeX (26.12.02)` next to it left ShinyForge looking for the old path, so a re-check said PKHeX was missing. When a saved path is gone, ShinyForge now looks for the same program in the folders beside the old one, picks the newest and remembers it (PKHeX, SysBot.exe and 3DS Capture).

## 2.1.3

### Changed
- **Every game has its own achievements.** Paired versions no longer share one set: FireRed and LeafGreen (Switch), X and Y, Omega Ruby and Alpha Sapphire, Sun and Moon, Ultra Sun and Ultra Moon, Let's Go, Pikachu! and Let's Go, Eevee!, Sword and Shield, Brilliant Diamond and Shining Pearl, and Scarlet and Violet each have their own Bronze to Platinum set - 20 sets, 1,152 achievements. Every achievement has its own name, and each version has achievements of its own: its version-exclusive Pokémon, its box legendary, its Ultra Beasts and Mirage Spot / Ultra Wormhole / Ramanas Park legends, its gym leader's type for the Hall of Fame (Sword: Bea's Fighting types, Shield: Allister's Ghost types...), Scarlet's ancient and Violet's future Paradox Pokémon, and its own Master Platinum.
- **Achievements you already earned are kept.** Progress from the shared sets moves to your game's own set the next time it's checked, with the date you earned it and no second pop-up.

### Fixed
- Sun / Moon achievements had the version exclusives the wrong way round (Alolan Vulpix and Buzzwole / Kartana are Sun's; Alolan Sandshrew and Pheromosa / Celesteela are Moon's), and X / Y counted Pokémon the Friend Safari has in both versions as exclusives. The self-test now checks every "exclusive" achievement against the other version's encounter data (breeding included).

## 2.1.2

### Changed
- **Shiny hunting without custom firmware is now explained everywhere.** The README, the User Guide and the setup section say you can shiny hunt on a standard, non-hacked Switch or Switch 2 through Pokémon Automation, with an ESP32-S3 board (linked: [this one on Amazon](https://www.amazon.com/dp/B0BVVGNBB3?th=1)) and a capture card. The guide's homebrew notice no longer says every hunt needs custom firmware.
- **ESP32-S3 board links.** Wireless trades and the event trade bot link a board that works ([on Amazon](https://www.amazon.com/dp/B0BYSB66S5?th=1)) in the README and the User Guide. In the app, the "Do you have an ESP32-S3 board?" question names it, and answering No opens it in your browser.
- Documentation check: the README lists the HOME Box Sorter, credits Pokémon Automation and RetroAchievements, and no longer says the installer downloads spreadsheets. PRIVACY.md lists what RetroAchievements receives. Fixed a sentence in the guide's Pokémon Automation section.

### Fixed
- Backups window (and other lists): with enough entries to scroll, the last column ran under the scrollbar. Rows now leave room for it.

## 2.1.1

### Changed
- **User Guide brought up to date.** Achievements now has its own section with step-by-step setup (point ShinyForge at your save, Check now, play), the Achievements page, how achievements are checked, stream pop-ups (Streamlabs and OBS) and numbered RetroAchievements steps. The quick start has a step to point ShinyForge at your save.
- Fixed outdated parts of the guide: the version and X.Y.Z numbering, the update size, the installer (it no longer downloads tracker spreadsheets), the BOT tag on game tiles, the cards on a game's page, the "All of the above must match" option, the system check's diagnosis and fixes, and leftover Windows-only notes. Added the achievements pop-up address, where achievements and the HOME Box Sorter's files are kept, and troubleshooting for achievements, stream pop-ups and RetroAchievements.

## 2.1.0

### Added
- **Achievements** (the new **Achievements** button at the top, or **Pop out** for a window of its own). Bronze, Silver, Gold and Platinum achievements for every Pokémon game RetroAchievements doesn't cover: X/Y, Omega Ruby/Alpha Sapphire, Sun/Moon, Ultra Sun/Ultra Moon, Let's Go, Sword/Shield, Brilliant Diamond/Shining Pearl, Legends: Arceus, Scarlet/Violet, Legends: Z-A and FireRed/LeafGreen on the Switch - 50 to 53 per game, 568 in all, from a first catch to champion challenges ("I Have the Best One Already", "The Ultimate Hipster", "Celestica Cultural Appropriation", "Malevolence Squared"...), alphas, marks, Tera Types, ribbons, shinies and long hunts. Each game's last Platinum is for earning all the others.
  - **All of them are possible**: the self-test checks every achievement against PKHeX's encounter data for each version - no shiny-locked Pokémon (shiny Zygarde in Legends: Z-A, shiny Xerneas, Origin Dialga...), no event-only Pokémon, no version exclusive the other version can't get.
  - **Tracked while you play**: ShinyForge watches each game's save folder (and reads the live FireRed / LeafGreen game on the Switch, and its hunters' logs) and checks the achievements whenever something changes. The first look at a game records what's already done quietly, with one summary pop-up. Progress bars for counts (catch 100, 10 shinies...).
  - **Steam-style pop-ups** at the bottom right of the screen, with a sound (both can be turned off), and **on stream**: *Stream pop-ups* adds a "ShinyForge Achievements" Browser source to every Streamlabs scene (bottom right; ShinyForge's web server serves the animated pop-up page). *Test pop-up* shows one.
- **RetroAchievements** for the Game Boy to DS games: your progress in each game from retroachievements.org (link your account with your user name and Web API key), and a pop-up for every new unlock while ShinyForge runs. When you're not signed in, ShinyForge says you need to log in to RetroAchievements (on the site and in your emulator) for unlocks to register, and opens the site for you.
- **HOME Box Sorter: Shiny Pokémon only** (Box Sorter). Sorts only your shiny Pokémon: they go first in the order of your sort rules, every other Pokémon goes after them in the order it was in.

### Changed
- **Windows only.** The macOS and Linux builds are discontinued: 2.0.2 was the last one (still on the releases page). Releases now have the Windows installer and portable ZIP only.
- On a narrow window the "ShinyForge" name beside the logo is hidden, so the buttons at the top never run into Back.

## 2.0.2

### Fixed
- HOME Box Sorter, renaming empty boxes: from box 51 on every rename was cancelled (the keyboard showed "HOME 511") - the keyboard's blinking text cursor was read as an extra "1". It's now forgiven when the keyboard's own N/16 counter shows the right length. The second try also failed every time ("the keyboard didn't open") because the cursor was left on the box name; it now steps back into the box first.

## 2.0.1

### Changed
- Updated the libraries ShinyForge is built on: Avalonia 12.2.1 (was 12.1.6) and the .NET 10 serial-port / system packages 10.0.15 (were 10.0.0). The bundled pokeldn source is now v0.69.8.

## 2.0.0

### The rebuild
- **One app on every system.** Windows now uses the same interface as macOS and Linux (Avalonia); the Windows Forms version is
  gone. Everything the Windows version had is in it - HOME Box Sorter, event trade bot, FullDex, hunter output, Streamlabs scenes,
  3DS controller, tracker reset, sys-botbase WiFi / USB, recording with Streamlabs scenes - and Mac / Linux get the parts that
  aren't Windows-only (hunter output, FullDex, event trade bot, 3DS controller...). The source is one library (`ShinyForge.Core`)
  and one app (`ShinyForge`).
- **One way of doing each thing:**
  - one capture-card reader shared by the HOME sorter, live views and Switch screenshots (cheap USB cards can only be opened once);
  - one picture decoder (SkiaSharp) on every system, and Windows text recognition as part of the program, not of one window;
  - one way to run the Python hunter on every system (output in the Hunter output card; on Mac / Linux a find used to wait for a
    typed answer nobody could give);
  - one way to send error reports to GitHub (the GitHub CLI when it's signed in, else the browser), one update watcher, one way
    to open links / folders, one edit-distance helper;
  - the 3DS controller speaks Luma3DS's InputRedirection itself (touch, ZL / ZR, C-stick, HOME / POWER) - Python and TPPFLUSH
    are no longer needed for it, and the state is re-sent every 50 ms so a lost "let go" can't leave a button held;
  - "Install to this PC" in Settings is gone - the installer does that (with an uninstaller);
  - FireRed / LeafGreen are hunted by ShinyForge's own hunter only (SysBot.exe's FRLG_EncounterBot option is gone - it did
    the same, with fewer features: no RNG, auto-catch, hunter output or shiny clips). SysBot.exe still hunts Let's Go,
    Sword/Shield and BD/SP.
- Only one ShinyForge runs per data folder on every system (starting it again brings the open window forward).
- An error inside a window no longer closes ShinyForge (it's reported in the health panel instead).
- Excel trackers are always updated on a thread Excel's automation supports.
- The HOME sorter's and event bot's "Files" buttons opened their folder in the web browser; they open the file manager now.
- The log views keep the newest 3000 lines and stay fast through long HOME sorter runs.
- **Smarter HOME Box Sorter:**
  - knows when your boxes / living dex are already sorted and says so; if living dex spots are still open it asks whether to
    search all of HOME's other boxes for Pokémon that fill them, and moves each one found into its spot;
  - lists what's still missing (also saved as `<output file>-missing.txt`) and which of your game saves has it (game, box, slot),
    so you can move it into HOME - the next run sorts it in from box 1 automatically;
  - **What's missing?** button: in a second, without the console, from the remembered boxes - already sorted?, swaps and time
    left, open spots other boxes can fill, what's missing from HOME and which saves have it;
  - **fast re-scan**: every box icon is remembered; a box that hasn't changed comes from memory with one look (about 8 s
    instead of ~2 minutes of summaries), only changed slots are read again. Strict comparison - tested to tell every shiny from
    its regular look. The search for missing Pokémon uses it too;
  - time estimates are measured on your console (summary reads and swaps).
- Planned: a sys-botbase for the 3DS inside Luma3DS's Rosalina (`docs/3ds-botbase.md`).

### Added
- **Event distribution trade bot** (Switch game page → Shiny Hunt card → **Event trade bot**). Gives out event (Mystery Gift) Pokémon one trade after the other. **Local wireless (offline) by default, through the ESP32-S3 board with pokeldn**: the board is the trade partner, so no console runs a bot and nothing goes online - Sword/Shield, Brilliant Diamond/Shining Pearl, Legends: Arceus, Scarlet/Violet, Legends: Z-A and Let's Go. ShinyForge runs pokeldn's trade host in the background, six queued events per session, and counts every trade. Online trades on request through a Switch with sys-botbase (Sword/Shield 1.3.2, BDSP 1.3.0, Legends: Arceus 1.1.1, Scarlet/Violet 4.0.0, Z-A 2.0.2). 3DS/DS events can be saved as files.
  - Events come from PKHeX's built-in Mystery Gift database (about 2,300 Pokémon cards, Gen 4 to Z-A), each one generated for the bot's trainer and checked by PKHeX's legality analysis before it's offered.
  - Game-aware: each game only offers its own cards, version-only cards only in their version (a Violet bot gives out the Violet Shiny Koraidon card, never Scarlet's Shiny Miraidon).
  - Region filter: American / International (English), Chinese, European, Japanese, Korean - a ticked region shows its own events plus every worldwide event, never events only other regions had; copies are made in a chosen region's language.
  - Pick events by search, shiny only, or all; fixed or random Link Trade code; every trade logged to `Documents\ShinyForge\Event Trades\trades.csv`; online, box 1 slot 1 is backed up and put back when the bot stops.
- **FullDex** (mamesj/fulldex: the DS games Diamond to White 2 and the GBA games Ruby to LeafGreen in widescreen at 60 fps). A **FullDex** button on those games' pages (Pokémon HOME card): installs FullDex from its official GitHub release (checked against its SHA-256 checksums; it then updates itself), starts it straight into the game, shows whether your own ROM of the game is in its ROMs folder, and finds the game's FullDex saves (`black2.sav`, `heartgold-fr.sav`, `rubyde.sav`...) in FullDex's saves folder, on a Switch SD card in a card reader, or read from FullDex on the Switch over WiFi (FTP, read-only). **Use this save** makes it the game's save for the Collection Tracker, DexTracker and the Pokémon HOME export. A game folder holding several games' FullDex saves now picks this game's by its name (a Diamond save was indistinguishable from a Pearl one).
- **mGBA saves for the Game Boy and Game Boy Color games** (Red to Crystal page → Pokémon HOME card → **mGBA**). mGBA keeps each save beside its ROM under the ROM's name; ShinyForge finds the ROMs in the ROMs folders (FullDex's, one you choose, a Switch SD card in a card reader) or on the Switch over WiFi (`/switch/pokemon-ds-wide/roms`, mGBA's folder, `/roms`; read-only), tells the games apart by the ROM header (a Red and a Blue save, or a Gold and a Silver one, are the same format), and **Use this save** makes it the game's save for the Collection Tracker, DexTracker and the HOME export. A game folder of Game Boy saves now picks this game's by the ROM beside each save.
- **FullDex: saves named after the ROM** (`Pokemon Black.sav` beside `Pokemon Black.nds`, from another emulator) are found next to the ROMs - on this computer, on a Switch SD card or from the Switch over WiFi (only each ROM's header is read) - matched to the game by the ROM header and listed as "not the one FullDex plays". When FullDex's own save (`black.sav`) is missing or empty but such a save has the progress, the FullDex window warns that FullDex starts the game from the beginning and says how to copy the save in. A game folder of DS / GBA saves also picks this game's by the ROM beside each.

### Fixed
- The bottom of the Hunt options window (the RNG minimum IVs) was cut off behind the Save bar and couldn't be scrolled into view.

## 1.6.0

### Added
- **HOME Box Sorter** (Windows, HOME tile → **Open HOME Box Sorter**). Sorts Pokémon HOME boxes or builds a living dex on an unmodded Switch / Switch 2, through a board flashed with Pokémon Automation's PABotBase2 firmware (your ESP32-S3) as a wired Pro Controller, plus the capture card. It has all of Pokémon Automation's Box Sorter and Box Sorter Living Dex options (filled in from your Pokémon Automation settings the first time), and adds:
  - **Exclude by markings**: per marking (● ▲ ■ ♥ ★ ◆) blue, red or either colour; excluded Pokémon stay in their slot, or aren't used and may go to the reject boxes.
  - **Fewer swaps**: the whole sort is planned first, Pokémon already in an allowed slot don't move, and the cursor never travels back between swaps.
  - **Checked on screen**: the cursor position, every box change, the box number, and the Pokémon after every swap; it stops with a screenshot at the first surprise. The summary menu is retried instead of failing ("does not find summary screen").
  - **Remembers where every Pokémon is**, saved after every swap; dry run writes the catalogue, the sorted result and the swap plan.
  - Reads both types (regional forms), ball, gender, shiny, alpha, Gigantamax, level, OT, ID, nature, ability, language, origin mark and markings from the summary screen with Windows' text recognition. Living dex picks the best duplicate (OT name, then lowest level).
  - **Check setup** shows what the board and capture card see, without pressing a button.
- **Much faster box changes** (HOME Box Sorter): crossing many boxes now presses L / R in a row and checks the box number once at the end (about 0.25 s a box instead of 2 s - a swap between box 2 and box 211 went from 7 minutes to under a minute). If HOME misses many quick presses it goes back to one checked box at a time.
- **Time left** (HOME Box Sorter): every 10 swaps the log says how long the rest should take.
- **Long-run warning**: opening the HOME Box Sorter explains that organizing HOME can take hours or days depending on how many Pokémon it reads and swaps, and that Stop / continue later keeps the progress.
- **Every Pokémon is its own** (HOME Box Sorter): each summary now also reads the six stats, nature, ability and four moves, stores them in memory and shows them in the log (level 1 stats, single digits that Windows OCR skips, are read from learned digit shapes), so look-alikes (e.g. a batch of shiny Throh or Baltoy) are recorded as separate Pokémon. The misleading "looks exactly like the last one" note is gone: it only appears when every detail matches, and slow summary transitions get 6 s instead of 4.
- **Stop and continue later** (HOME Box Sorter): progress is saved as it goes (each box read, each swap). Stop asks whether to keep it so the next Start continues where it left off, or to start over with a fresh scan; Start offers to continue a stopped run or reuse a dry run's scan with the same settings. Missing living dex Pokémon are looked up in the remembered boxes first (nearest one, confirmed on screen).
- **Box 1 is kept free** in the HOME Box Sorter: HOME puts gifts and transfers there, so nothing is sorted into it and no range may include it (the window explains the rule and what to change). Every scan starts at box 1 and reads up from there; a new arrival in box 1 that fills a missing living dex slot moves into the dex.
- **Forms told apart from the box icons** (HOME Box Sorter): HOME's summary doesn't say the form, so each Pokémon's icon is matched against Pokémon Automation's HOME sprites of its species (shape and colours) - Minior cores, Alcremie creams and sweets, Vivillon patterns, Unown letters, Squawkabilly plumage... Only a clear match fills a slot for a particular form; gender differences come from the ♂/♀ on the summary.
- **Error reports to GitHub**: when the HOME Box Sorter fails, its log is kept and ShinyForge offers to file an "[Error report]" issue (GitHub CLI when signed in, else the pre-filled issue page), with personal details, OT names and IDs removed.
- **Origin mark living dex** (HOME Box Sorter): build the living dex from one origin mark (GO, Galar, Let's Go, BDSP, Legends: Arceus, Scarlet/Violet, Z-A, Alola, Kalos, Game Boy, GBA). Only Pokémon that can have the mark get a slot (PKHeX game data, forms included only where they exist), the box range is checked against that number with the setting to change, and Pokémon with other marks go to the reject boxes.
- **Box names**: after sorting, empty boxes are renamed "HOME n" (box number), optionally living dex boxes after their dex numbers ("Shiny 31-60"); **Rename empty boxes** does it for all of HOME. Typed on the Switch keyboard and checked before it's confirmed.
- **Search all boxes for missing Pokémon** (HOME Box Sorter, on by default): when a living dex slot has no fitting Pokémon in the dex and reject boxes, the other boxes are read - all 300 if needed - before it's left empty. Boxes remembered to hold a match go first, the search stops when everything is found, and found Pokémon go straight to their slot without moving anything else.
- The dex and reject boxes are read in one sweep in the shorter direction.
- **Box range check** in the HOME Box Sorter: from the chosen living dex style (and the shiny dex after it) it works out how many boxes are needed and warns when they don't fit - past the last box, overlapping the reject boxes, or a reversed reject range - with the exact setting to change (e.g. "change Reject Box Range Start to 104"). The sorter won't start until it fits.
- **No detours through the reject boxes**: a Pokémon already in the living dex boxes that fits your settings goes straight to its dex slot; only Pokémon that don't belong go to the reject boxes.
- **Path of least resistance** in the HOME Box Sorter: moves are costed in button presses, boxes go the shorter way round (HOME's boxes wrap: L on box 1 goes to box 300), the copy that's quickest to bring over is used, and leftovers go to the nearest free reject slot.
- **Shiny Dex after the regular dex**: with Shiny Dex on, the regular living dex is filled first and the shiny dex starts in the box right after its last box (regular ends in box 84, shiny starts in box 85). "Shiny only" keeps Pokémon Automation's behaviour. The window shows which boxes each dex uses.
- **Exclude Pokémon GO Pokémon** in the HOME Box Sorter (GO origin mark or "first met in Pokémon GO"): they stay in their slot or aren't used, like excluded marked Pokémon.
- **Keep the console awake** (HOME page / HOME Box Sorter): the controller board nudges the right stick every few minutes so an unmodded Switch / Switch 2 doesn't dim or sleep. Tested: it wakes a dimmed screen and changes nothing in HOME.
- **Live console screen** on the HOME page and in the HOME Box Sorter window. It shares one capture-card connection with the sorter, so it works with cards that only one program can open, and it lets go of the card when you leave the page.

### Fixed (during testing)
- A run stopped after reading a box ("The box view (after the summaries) didn't show up") when Windows' text reader dropped a "1" from the box counter (114/300 read as 14/300). The box view is now recognised by the counter's shape, a reading that matches the counted characters is enough, and "1", "11", "111" are read without OCR. The reason a run stops is now also written to its log.
- Some levels were read as 0; GO Pokémon were logged as "excluded by markings".
- A run stopped at box 124 on Rhyhorn (No. 0111: thin 1s misread). The dex number is now checked against the species name (PKHeX's names), and a Pokémon whose summary can't be read stays where it is instead of stopping the run.
- A run stopped going from box 156 to 157: HOME was still sliding the box in, the press was taken as lost and repeated. Box changes now wait up to 2 s, and the box counter re-syncs the count instead of stopping. Box numbers HOME's OCR can't read ("117") are read with the digits spaced apart, and digit shapes learned from the screen.
- A lost R press on the summaries made one Pokémon count twice and shifted every later slot. Each R is now checked (the previous/next icons must change) and the cursor must end on the box's last Pokémon, else the box is read again.
- Level 5 and level 11-19 Pokémon (Durant in box 108, Munna in box 111 and about 70 more) were read as "Lv. 0": Windows OCR skips a lone digit and thin "1"s. The level is now also read from the digit shapes, which ShinyForge learns from every level OCR reads correctly.
- A sort stopped with "The cursor didn't reach row 2, column 3" (GitHub issue #3): while a Pokémon is carried HOME shows a white glove instead of the red arrow. The glove is now recognised.
- A sort stopped after 13 hours with "The controller board never finished a button press": when the board stops answering, ShinyForge now connects to it again and carries on (positions are checked on screen afterwards). The wait for a press is 15 s instead of 70 s.
- Natures, abilities and moves misread by OCR ("H a Sty", "t Swim", "• Fire Punch") are matched to the real names, so the same Pokémon always gets the same details.
- The app log filled with "No JPEG data found" lines from the HOME capture card (GitHub issue #3): these are now logged at most once a minute with a count.
- 3DS hunt (GitHub issue #4): when the connection to the 3DS drops but the 3DS still answers, the hunt starts again by itself (up to 3 times an hour) instead of staying stopped. Walking for 5 minutes without any wild encounter now shows a warning (the hunt had walked silently for almost 3 hours). The shiny-clip buffer waits for the 3DS Capture window instead of failing and restarting every minute.
- Searching a game folder for save files that can't be read showed an error report; it now says so in the save status line.
- Closing the HOME Box Sorter window while a run was stopping could throw inside the sorter's clean-up.
- README: what to do when Windows blocks the installer (SmartScreen, "Unblock", Smart App Control) (GitHub issue #1).
- A run went wrong at box 124: the summary menu didn't open, the lost Down moved the cursor, and the summaries were then read from the wrong Pokémon on into later boxes. The cursor is now put back before every try, the summary must show the Pokémon the box view showed, and the box must be unchanged after the summaries (else it's read again). A different box number only re-syncs the count when two pictures agree.
- A run stopped at box 128 ("The cursor didn't reach row 1, column 1"): red Pokémon (Scizor, Slugma, Magcargo) hid the red cursor arrow. The cursor is now found from its name tag's red underline and the arrow's triangle shape, with the box name as a fixed fallback.
- Single-digit levels ("Lv. 5") were read as 0; the G-Max mark was reported for species that can't Gigantamax.

## 1.5.0

### Added
- **Hunt profiles.** Keep several hunts side by side (**Hunts** in the top bar, or **Hunt profiles** on a game's hunt card): name, game, target Pokémon and notes. Each game's bot has one active hunt; making another hunt active pauses the first with its time and encounters kept, so you can start a different hunt and come back. A shiny of the target finishes the hunt by itself (Python hunter and 3DS bot), or click **Found it!**. Finished hunts can be reopened.
- **Hunt timer.** Each hunt counts the time its bot actually hunts (Python hunter, SysBot.exe or the 3DS bot), or the time you hunt by hand with **Start timer**. It shows when the hunt was started and finished, the hunting time and the time from start to finish. Time a bot hunted while ShinyForge was closed is added from its encounter log. The active hunt's timer is on the game's hunt card and in the overlay files `hunt_timer.txt` / `hunt_name.txt`. Statistics can be shown per hunt profile.
- **Hunts are found by themselves.** When a bot starts hunting a game with no active hunt, a paused hunt of the same Pokémon continues, or a new one is made from the encounter log (target, start date, encounters and hunting time since the last shiny).
- **DexTracker opens for the game you're on**, after adding that game's own save (a save of another game is never added).
- **DexTracker** ([TheNinjask/DexTracker](https://github.com/TheNinjask/DexTracker), MIT) is built in and replaces the Living Dex planner and the per-game Pokédex window. ShinyForge serves it on this PC only and opens it from the **DexTracker** button or a game's **Open Pokédex in DexTracker** (on that game's own Pokédex). Your dex is saved in `DexTracker\savefile.json` in ShinyForge's data folder with backups, and **Sync now** marks every Pokémon of your save in it (National / Shiny Dex, Form Dex, the game's Pokédex, OT Registry) - only empty slots, nothing you entered is changed.
- **3DS controller** with [TPPFLUSH](https://github.com/u93132/TPPFLUSH) (MIT): press 3DS buttons, use the circle pad / C-stick and tap the touch screen from the PC (buttons or keyboard) through Luma3DS InputRedirection. On every 3DS game's page.

### Changed
- The Pokédex tracker spreadsheets are no longer downloaded (not by the installer, not from the game page). Spreadsheets you already have are still updated on every sync.
- The download is much smaller: the Living Dex pictures (Pokémon HOME renders) and the per-game Pokédex sprite sets are gone.

## 1.4.2

### Added
- **YouTube title for every recording.** When a recording stops, `Recording_NNNN - YouTube title.txt` is saved next to its videos with a catchy title and a few more ideas. They're based on what happened: how long it ran, encounters logged, shinies or stop targets found. The titles never name the Pokémon. The file also lists what was found and where it is in the videos.

### Changed
- **Closing ShinyForge stops what it runs, after asking.** When a hunt (Python hunter, SysBot.exe, 3DS bot) or a recording is running, closing ShinyForge lists it and asks whether to stop it too. Before, the hunter kept pressing buttons on the Switch with ShinyForge gone. With nothing running, ShinyForge just closes.

### Fixed
- A working recording could be stopped after 20 seconds with "The recording didn't start" (seen when the capture card sends almost no sound, e.g. while the Switch sleeps). Windows' folder listing keeps showing an open file's starting size (0 bytes), and the start check (and the "file hasn't grown" health check) only looked at that listing. They now read each file's real size.
- 3DS Capture window recordings and their sound failed with FFmpeg 9 ("Option thread_queue_size cannot be applied to input url"). FFmpeg 9 made that an output-only option, so it's now only used with FFmpeg 8 and older.

## 1.4.1

### Added
- **Shiny failsafe.** A find stays held until you press **Keep hunting** yourself. If the Switch falls asleep while a shiny waits and you reconnect with its IP address, ShinyForge no longer restarts the hunter (a restart reset the game and lost the shiny). A hunter started while a find is held presses nothing until you answer, the phone remote won't start it, and **Start hunting** asks first because starting resets the game.
- **Shiny clips** button on the Shiny Hunt card: opens the folder the shiny clips are saved in.

### Changed
- The same Pokémon coming back (same PID) is fixed quietly: no more "already found earlier in this hunt" warnings, beeps or banners. The hunter still retries the reset / adds random timing by itself, and you're only told when it can't be fixed.

## 1.4.0

### Changed
- **Works with the newest sys-botbase (sys-botbase-cpp 3.33).** sys-botbase-cpp has only 3 MB of memory: once a game or the Homebrew Menu runs, a screenshot asked from it doesn't fit (`std::bad_alloc in pixelPeek` in its log) and it stops answering until the Switch restarts. That's the "sys-botbase is frozen" message. With sys-botbase-cpp, ShinyForge now takes every Switch screenshot from the capture card the Switch is docked to (opening games, the FTP app, user picker, saving, closing, the phone remote) and never asks sys-botbase-cpp for one. The card is found by itself (the one your Switch games record from, else an Elgato card) or named in **Settings → Switch → Capture card for screenshots**. The original sys-botbase 2.x works as before.
- **The hunter works with sys-botbase-cpp.** sys-botbase-cpp answers only one connection at a time. The hunter's button presses, memory reads and screenshots now share one connection (it used to open two, and the second got no answer: "no game is running"). Its shiny screenshot and auto-catch bag checks come from the capture card with sys-botbase-cpp.
- The **sys-botbase** window says where screenshots come from, and the warnings against using sys-botbase-cpp over WiFi are gone.

### Fixed
- **The update banner goes away after the update.** It used to keep saying e.g. "1 update(s) available (pokeldn)" after pokeldn was updated. It now follows every update, install and check: it lists only what's still pending and closes when nothing is left. A banner you closed stays closed.
- **Closing a game with sys-botbase-cpp.** sys-botbase-cpp 3.33 keeps reporting the last game as running after it was closed, so the close was retried and its A press started the game again. ShinyForge now asks whether that game really still runs.
- **Stopping the hunter lets go of its buttons.** A hunter stopped during a soft reset left A+B+START+SELECT held with sys-botbase-cpp, and the game kept restarting.
- **A new connection right after another one** is no longer reset by sys-botbase-cpp (it rebuilds its listening socket when a client leaves). Such a connection is now noticed and made again.
- **The header's Guide button is no longer hidden** behind a long page title (e.g. "Nintendo Switch › Pokémon LeafGreen (Switch)"). The title is shortened with "…" instead.

## 1.3.3

### Fixed
- **The update banner no longer covers its Review button.** When the hourly update check showed the banner while ShinyForge was hidden in the tray, the message stretched over the Review button once the window came back. The banner now lays itself out again whenever its size changes, and its buttons always stay on top.

## 1.3.2

### Fixed
- **The shiny-clip buffer comes back after ShinyForge reopens.** A hunt keeps running while ShinyForge is closed, but its clip buffer used to stay off until a hunt was started again. Now the game page starts it again as soon as it sees the hunt running.
- A clip-buffer FFmpeg left running by a ShinyForge that was closed without stopping it (crash, ended from Task Manager) is stopped before the new buffer starts, so two never write into the same buffer.

## 1.3.1

### Added
- **Start over (reset tracker)** on the Collection Tracker card: for starting a game over. It turns off monitoring for the game, forgets the save chosen for the tracker and sets every 'In Box', 'OT' and 'Shiny' mark back to N in the game's tracker spreadsheet(s), after a backup copy of each.
- **Console frame pictures download by themselves.** They are published on ShinyForge's GitHub page (release `console-frames-1`); when pictures are missing, starting a recording or making the Streamlabs scenes downloads and unpacks them (installed: Documents\ShinyForge\Console Frames). Pictures you already have are never replaced.
- **Streamlabs scenes are checked.** After the scenes are made, every game window is checked to fill its console screen exactly; a scene that doesn't fit is laid out again, and the result is listed per scene. Starting a recording makes the console's scene when Streamlabs doesn't have it yet.

### Changed
- Streamlabs scenes are sized from the picture Streamlabs really captures (the 3DS Capture window size is only the fallback).

## 1.3.0

### Changed
- **Recording is yours alone.** Start recording no longer checks, opens or loads the game on the Switch (it used to press A through the title screen, which could start a new game). It never controls the console; it only records.
- **Start recording opens Streamlabs Desktop** (if it isn't open) and switches it to the game's console scene, then records. A few seconds in, the Record card confirms the file is being written; if nothing is written, the recording stops and says why.
- **Recordings use the right console frame automatically.** The Record card's Frame now starts on **Automatic**, which uses the console the selected game belongs to (Game Boy, Game Boy Color, Game Boy Advance, DS, 3DS, Switch 1 or Switch 2), with the game fitted exactly into the console's screen(s). Switch games get the Switch 2 frame from the Switch 2 capture card ("USB Video") and the Switch 1 frame otherwise. Shiny clips get the same frame. A saved frame from another console is replaced by the right one, and a missing frame picture is named in the recording status.
- **Recording the Streamlabs window** adds no second frame on top of Streamlabs' own console scene.

### Fixed
- Choosing the Switch 2 capture card ("USB Video") now picks its own sound ("USB Digital Audio") instead of the Switch 1 card's.

## 1.2.9

### Added
- **Pokémon HOME on the Switch page.** A new tile after the Switch games opens a page with only **Pokémon Automation**, which starts Computer Control and shows its Pokémon HOME programs (Box Sorter, Box Sorter Living Dex and Page Swap).

## 1.2.8

### Changed
- **The Python hunter runs inside ShinyForge on Windows.** No console or preview window opens any more: the new **Hunter output** card on the FireRed / LeafGreen page shows its live output (and the picture it sees in vision mode). After a find, **Keep hunting** and **Stop hunter** buttons replace typing an answer. A hunt keeps running if ShinyForge closes, and its output comes back when ShinyForge opens again.

## 1.2.7

Fixes from a live test of the Switch features on a real Switch (FireRed / LeafGreen).

### Fixed
- **sys-botbase-cpp can no longer trap you.** On consoles like the tested one, sys-botbase-cpp runs out of memory when it's asked for a screenshot over WiFi and then stops answering until a restart. ShinyForge now never asks it for that screenshot over WiFi, recognises a frozen sys-botbase (it used to call it "old (original)" and grey out Restore), keeps **Restore previous sys-botbase** available, and explains how to start the FTP app by hand for it. Installing sys-botbase-cpp over WiFi asks first with that warning (default No), and Enter in the sys-botbase window no longer installs it (Close / Restore is the default button).
- **Restore puts the original sys-botbase back, not cpp.** Reinstalling sys-botbase-cpp used to "back up" cpp itself, and Restore then used that copy. Backups that are a sys-botbase-cpp build are skipped.
- **Starting a hunt while another game is open** names the game (not its title ID) and offers to close it - for FireRed / LeafGreen also to save it first. The same for the FTP app (Checkpoint saves, sys-botbase install): no more "press HOME, X, Close yourself".
- **SysBot.exe hunter:** the game is opened first, like for the Python hunter (SysBot stopped at once when the game wasn't running).
- **No save in the game for this Switch user** (FireRed / LeafGreen): ShinyForge used to press A into NEW GAME and report the save as loaded, and the hunter then walked around blind. Now it stops with "no save for this Switch user", and the hunter never starts without a loaded save.
- **The hunter could be started only once:** after it stopped on its own, its console window (left open to show why) made ShinyForge say "already running".
- **Hunt options apply to a running hunt** from its next encounter (stop targets, rules, auto-catch, notifications) - no Stop + Start needed.
- **Stop Python hunter** marks the hunt as stopped (the status file kept saying "hunting") and says so in the status bar. When the hunter stops on its own, the message says why.
- **Statistics** explain why they show fewer encounters than the log: repeats of the same RNG frame (the same Pokémon right after itself) aren't counted.
- **Clips of a stop target that isn't shiny** are named `Found_<Pokémon>_...` instead of `Shiny_...`.
- **Pokédex / Sync now (live from the Switch)** never read another game that happens to be running, and a game without a loaded save is an error instead of "0 Pokémon". The Pokédex then shows the save file instead of an empty dex.
- **Only one ShinyForge** (per data folder): starting it again brings the open window to the front instead of a second copy.
- **Pokémon Automation:** if Windows marks it as downloaded from the internet (it then asks "The publisher could not be verified" at every start), ShinyForge offers to unblock it; cancelling Windows' question no longer shows an error.

## 1.2.6

### Added
- **Install all updates** button in Tools & Updates: installs every update ShinyForge can install itself, one after the other, and then says what happened to each (one that fails doesn't stop the others). Updates that need you (for example a SysBot you built yourself) are listed.
- **3DS Capture is checked for updates** against the download on 3dscapture.com, and its update installs with one click (the new version is unzipped next to the old one, which is kept).

### Changed
- **Every tool's row says what the check found**: "Up to date" with the newest version it compared against, "Update available", or why it couldn't check (a version that couldn't be read is shown, never passed off as "up to date"). Excel's row says it's updated by Office itself. Long paths are shortened so they fit.

### Fixed
- **No tool can be skipped silently any more.** Every installed tool goes through the same comparison, and any installed tool that wasn't checked is reported on its row.

## 1.2.5

### Fixed
- **pokeldn and esptool updates are found even if Wireless trades was never set up.** Their update check only ran after the Wireless trades setup was finished, so a pokeldn installed another way (for example with "Install all missing") showed "Installed" in Tools & Updates but was never checked, and "No updates found" was shown. Every installed tool is now checked.

## 1.2.4

### Fixed
- **Tool updates show up while ShinyForge stays open.** The check only ran when ShinyForge started, so a release made later (pokeldn published three versions in one night) wasn't seen until a restart. Now ShinyForge checks again every hour while it's open and shows a banner when something new appears (each update is announced once). Tools & Updates also checks again by itself when its last answer is more than 10 minutes old.
- **Updates aren't missed when GitHub's limit runs out.** GitHub's API answers only 60 questions an hour per computer; once used up, every GitHub tool's check (pokeldn, SysBot, Pokémon Automation, esptool, sys-botbase, PKHeX) failed quietly and "No updates found" was shown. The newest version is now read from the release page itself, which has no such limit (the API is only a fallback), and ShinyForge's own update is still offered with its download when the API is busy.
- **"Couldn't check" is said out loud.** If a tool can't be checked (offline, GitHub busy), Tools & Updates names it instead of saying "No updates found".

## 1.2.3

### Fixed
- **"Install all missing" installs every tool shown as "Not installed".** In Tools & Updates it skipped tools ShinyForge doesn't need yet (pokeldn and esptool before the wireless-trades setup, the optional Pokémon Automation) and answered "Everything is already installed". Now it covers every missing row; tools that can't be installed automatically get their download page opened. The startup message still only offers what's needed now.
- **"Tools & Updates" title** (Windows): the "&" was hidden ("Tools  Updates").

## 1.2.2

### Fixed
- **Tools & Updates finds updates for every tool.** A newer pokeldn (and other GitHub tools such as Pokémon Automation and SysBot) was found but not shown: the next check reset the tool to "Installed". Now each outdated tool shows "Update available", the versions and an **Update** button in its own row, and keeps it until it is updated.
- **Python updates are found.** The check asked winget which programs it can upgrade, and winget only knows programs it installed itself, not Python from python.org. Now the version each program really has (Python, FFmpeg, Streamlabs, 3DS Capture, Excel) is compared with the newest one winget offers, and Update upgrades any copy.
- **No false Streamlabs update.** Streamlabs updates itself, so winget's record could be older than the installed version and show an "update" to an older one.
- **PKHeX and the PKHeX library use the same version check as every other tool.** On Linux, FFmpeg and Python updates are shown in their own rows.

## 1.2.1

### Changed
- **Each game only shows what its bot can do.** Every game was checked: shiny RNG manipulation and auto-catch only appear for FireRed / LeafGreen (Switch), no longer (greyed out) for Ultra Sun/Moon and the other 3DS games; Gen 1/2 Virtual Console games no longer show natures or 0-31 IV rules (they have no natures and use DVs), and Gen 1 has no gender choice; GBA games no longer show "Find in Checkpoint".
- **Outside programs check their equipment first.** 3DS Capture: a capture board is plugged in. Recording: the chosen capture card is connected. Tracker spreadsheets: Excel is installed. Python hunter: its Python packages are there (missing ones are installed with pip). Pokémon Automation: a capture card, and a microcontroller or a reachable sys-botbase. Missing hardware shows what to plug in, with Retry / Ignore (open anyway) / Abort.
- **Cancel on the IP question still opens the game list.** Anything that needs the console asks again.

### Fixed
- **The game list no longer scrolls past the last game** (Windows): it could scroll screens of empty space, and stayed too long after maximizing. There's also no more empty band under each console's header.

## 1.2.0

### New
- **Stop targets for every game with a bot.** Each game has its own list: pick any Pokémon you can get in that game (type its name or number), its **form**, **gender** and **shiny** (shiny only, not shiny, and star / square in Sword/Shield). The list comes from PKHeX's game data, without event gifts. Impossible picks are refused with a warning: a male Chansey, a female Magnemite, a shiny Zacian in Sword (shiny-locked), a form the game doesn't have. The bots still stop on every shiny on top of the targets.
  - FireRed / LeafGreen (Python hunter) and 3DS games check every target (**Hunt options** / **Stop rules**).
  - SysBot.exe games (Let's Go, Sword/Shield, BD/SP) get a **Stop targets** button. SysBot uses the first target; gender needs the *TargetGender* condition in a self-built Sys-EncounterBot.
  - The old "species, comma separated" box is moved into the targets automatically.
- **Auto-catch: choose the ball by name** (Master, Ultra, Great, Poké, Net, Nest, Repeat, Timer, Luxury, Premier, Dive, Safari). The hunter reads your Poké Balls pocket to find it, then picks it in the battle bag one step at a time, checking every step on a screenshot. If a step fails it throws nothing and leaves the battle to you. It warns at the start of the hunt if the ball isn't in your bag. Tested in a real Deoxys battle (Great Ball, and Timer Ball further down the list).
- **Tool versions in Tools & Updates**: every tool shows the version you have next to its name.
- **SysBot must be up to date**: before a hunt or a tool starts, an outdated SysBot.exe asks to be updated first (Yes = update, No = continue this time, Cancel = stop). A copy built from source opens the download page to rebuild.

## 1.1.1

### New
- **Update checks for every tool**, not just ShinyForge. At start-up and in **Tools & Updates** ShinyForge now also checks:
  - **SysBot.exe**: a copy ShinyForge downloaded updates with one click. A copy you built from source (with your own routines, such as FRLG) is only reported, because the download wouldn't have them.
  - **esptool** (for the ESP32-S3): one-click update.
  - **Pokémon Automation**: its version comes from the unzipped folder. The update opens their download page; unzip the new version next to the old one and ShinyForge uses the newest.
  - **sys-botbase on the Switch**, when the Switch answers and no hunt is running: the original against olliz0r's latest release, sys-botbase-cpp against Pokémon Automation's.
  - **FFmpeg and Python on macOS / Linux**: Homebrew updates them with one click; on Linux the apt command is shown (it needs your password).
- The new checks run at the same time, so start-up isn't slower.

### Changed
- With several Pokémon Automation versions unzipped, ShinyForge starts the newest.

## 1.1.0

### New
- **The right game before recording.** Pressing **Start recording** on a Switch game first checks which game runs on the Switch. If nothing (or the FTP app) is open, ShinyForge starts your game. If your game waits behind the HOME menu, it brings it back. If another game is open:
  - **FireRed / LeafGreen:** ShinyForge asks whether to save it first. **Yes** saves it in the game (START → SAVE, every step read from screenshots), closes it and starts your game. **No** closes it without saving.
  - **Other Pokémon games:** save it yourself, press OK, and ShinyForge closes it and starts your game.
  - **Any other game:** save and close it yourself, then press OK. ShinyForge never closes a game it doesn't know.
- **sys-botbase button** on every Switch game page (Shiny Hunt card). It shows which sys-botbase the Switch runs and can install Pokémon Automation's **sys-botbase-cpp** onto the SD card over WiFi. The old files are backed up first, and **Restore previous sys-botbase** puts them back. After a restart ShinyForge checks that screenshots still work, because it needs them: on some consoles sys-botbase-cpp 3.33 runs out of memory taking one.
- **USB connection (Windows).** With sys-botbase-cpp, ShinyForge can talk to an undocked Switch over a USB-C cable (WinUSB driver via Zadig). WiFi stays the default, since USB means no capture card picture: recording is off while on USB, and the Python hunter needs WiFi. If only the other connection answers, ShinyForge follows it by itself.
- **Pokémon Automation button** on every Switch game page. It starts Pokémon Automation's Computer Control (unzip it yourself; nothing of theirs is bundled) and opens that game's program list. Their programs automate every Switch Pokémon game, including on an unmodified Switch with a microcontroller and a capture card.

### Changed
- Choosing a game on the HOME menu now starts on the **first game**, never a user icon. LEFT is pressed one step at a time with a screenshot each, because the row wraps around and quick presses get dropped. Missed presses are retried, and a Switch that ignores the controller is reported as such instead of "not installed".
- Reading the Switch's title, the live collection and the phone remote's screenshot no longer touches the virtual controller, so a running hunt keeps it.

### Fixed
- After a failed memory read, ShinyForge waited 15 seconds for a line sys-botbase-cpp never sends and could fall out of step.
- Python hunter: with no game open, sys-botbase's error lines were taken for a game ID, and later reads came back out of order. A failed read with sys-botbase-cpp ("0") could stop the hunter.
- Closing a game no longer presses HOME blindly when a screenshot fails (that could open the game again).
- Pokémon Automation's web pages now open on macOS and Linux.

## 1.0 (build 15)

### New
- **Both screens for DS and 3DS games.** Games from Gen 4 to 7 on DS and 3DS now record the top and bottom screens together, top above bottom like a real console (**3DS Capture – Top + Bottom (stacked)**). Game Boy, Game Boy Color and Game Boy Advance games record the one screen they use; Switch games record the capture card.
- **3DS sound in recordings.** 3DS Capture plays the 3DS sound it gets over the USB cable on the speakers, so there was no input to record it from. ShinyForge now records that program's sound directly (Windows 10 2004 or newer) and picks it automatically for 3DS games. Switch games automatically get the capture card's own audio.
- **Console frames.** Recordings can be placed inside a picture of the console: Game Boy, Game Boy Color, Game Boy Advance, Nintendo DS, 3DS, and Switch 1 or Switch 2 for Switch games. The game picture is fitted exactly into the console's screen holes. The PNGs go in `Desktop\Console Frames` (or a folder chosen in Settings), with a `screen_positions.json` saying where each screen is.
- **Black borders cut off.** 3DS Capture shows DS, Game Boy and GBA games with black bars inside the 3DS screen; recordings keep only the game picture. Measured on real games: Pokémon Red (Game Boy), Ruby (GBA, shown 1.5× on the 3DS) and Pearl (DS).
- **Streamlabs scenes.** A new button on the Record Gameplay card sets up Streamlabs Desktop while it's open (ShinyForge offers to start it): one scene per console with the game fitted into the console picture, the same way as the recordings. Scenes that already have a console's name are updated, not copied; existing capture sources are reused; with Dual Output the vertical canvas is laid out too.

### Fixed
- With a 3DS plugged in, 3DS Capture adds the board's id to its window names, so recording the 3DS windows by name could miss them. ShinyForge now finds them either way.
- A minimized 3DS Capture window records nothing. ShinyForge now brings the screen windows back (without taking the focus) when a recording starts.

## 1.0 (build 13)

### New
- **Self-diagnosis in the system check.** Select a problem to see what went wrong and step-by-step solutions. Where it can, ShinyForge also fixes it itself: restart the hunt, test the Switch / 3DS connection, repair the data folder, move the overlay to a free port, trim its logs, or check for an update.
- **Report to GitHub.** If a problem stays after the fix, **Report to GitHub** opens a filled-in bug report for ShinyForge in your browser. It has the problem, the diagnosis, the fix result, your version and OS, and the end of the log. Your user name, PC name, folders and IP / e-mail addresses are removed. Nothing is sent until you press **Create** on GitHub.

### Changed
- **Minor problems no longer interrupt you.** Problems that don't affect hunting or playing (overlay / remote, shiny clips, recordings, collection tracker, backups, background hiccups) don't show a banner, play a sound or alert your phone. They go to `issues.log` and appear under **Show minor issues**, where they can still be reported.
- Crash reports now keep the error details (stack trace) for the GitHub report. On macOS / Linux, unexpected errors now also show up in the system check.

## 1.0 (build 12)

### New
- **3DS Virtual Console: ShinyForge opens the game.** If the Game Boy game isn't running (or is still on its title screen), **Test connection** and **Start hunting** press A on the HOME Menu to start the selected game or go back to a suspended one. Then they go through the title screen and CONTINUE and search again. Luma's debugger can't start Virtual Console games itself, because they use APT, so buttons are used.

### Fixed
- **3DS Virtual Console: wrong memory found on a real 3DS.** The first test on hardware took the system module `ro` for the game and then matched random bytes ("Trainer ????9999999"). `ro` is now skipped. The Game Boy memory must now pass more checks: every party Pokémon (species and level), not just the first, plus a real trainer name.
- The 3DS's processes and where the Game Boy memory was found (and how long the search took) are written to `shinyforge.log`, to find the Virtual Console game's real process name.

## 1.0 (build 11)

### New
- **3DS Virtual Console hunting: Red, Blue, Yellow, Gold, Silver, Crystal** (English). ShinyForge finds the Game Boy's memory inside the 3DS's Virtual Console emulator by searching for your party list. Your save must be loaded. It then reads the wild Pokémon's species, level and DVs, using the RAM addresses from the pret disassemblies. Soft resets use A+B+Start+Select, and running away picks RUN. Tested on a simulated 3DS; not yet on a real one.
- **Shiny after moving up.** A game's Pokédex now says for each Pokémon you own whether it will be shiny in later games:
  - **Gen 1 / Gen 2:** its DVs, and whether Pokémon Bank makes it shiny after Poké Transporter (the Gen 2 rule: Def, Spe and Spc DV 10, Atk 2, 3, 6, 7, 10, 11, 14 or 15).
  - **Gen 3 - 5:** shinies stay shiny, since the PID is kept. "Shiny value" 8 - 15 is noted, but not promised, because Bank is reported to keep those normal.

### Changed
- **Living Dex:** no more locations ("where in ..."). They're in each game's own Pokédex.

## 1.0 (build 10)

### New
- **ShinyForge opens the game on the Switch and starts the hunt.** After reading Checkpoint saves over WiFi, ShinyForge offers to go back to the game. It closes the FTP app, opens the game and, for FireRed / LeafGreen, loads your save and starts the shiny hunt. **Start hunting** does the same when the game isn't open yet.
- **Finds the game on the Switch by its icon.** The cursor starts on the first game of the HOME menu (checked on a screenshot). ShinyForge then goes along the HOME row and, if the game isn't there, through **All Software**. Each game is compared with the official icon of the game you picked (all languages), and nothing is started until the right one is selected. Tested on a real Switch: it found LeafGreen on the HOME row and Pokémon Shield in All Software.
- **You choose the Switch user.** When the Switch asks "Who is using the software?", ShinyForge shows that screen and asks which user should play, then selects that user. This works for opening games and for opening the FTP app.

### Fixed
- The FTP app (ftpd / Checkpoint) runs under the title ID of the game it was started from, so it's no longer mistaken for that game.
- A sys-botbase press the Switch refuses (stuck virtual controller) is noticed: the controller is reset and the press repeated once.
- ShinyForge never closes a game you're playing. Only the FTP app it opened itself is closed.

## 1.0 (build 9)

### New
- **Read Checkpoint saves from the SD card inside the console, over WiFi.** In **Find in Checkpoint**, choose "inside the Switch / 3DS". Turn on Checkpoint's own FTP server (port 50000) or start the ftpd app (port 5000). ShinyForge then downloads only the game's backups and reads them like a card in the PC. It only reads: it never changes anything on the console. Unchanged files aren't downloaded again. Works on Windows, macOS and Linux.
  - **Switch: ShinyForge starts the FTP app itself** through sys-botbase. It asks you to close the game (and checks that you did), then starts a game while holding R to open the Homebrew Menu, picking the first user if the Switch asks who's playing. It then finds ftpd or Checkpoint by its icon and starts it. Tested on a real Switch: it found ftpd and read the Checkpoint backups of 10 games, including a Switch LeafGreen save.
  - **3DS:** ShinyForge asks you to save and exit the game and open the FTP app before it continues.

- **The Living Dex now covers every Pokémon HOME box slot, with Pokémon HOME's pictures.** It has **1,391 slots**: all species plus every regional form, other form, female look and Alcremie cream/sweet. The list was checked slot by slot against Serebii's HOME depositable list and PKHeX's forms. A slot counts as owned only when the form, gender look and sweet match. Shiny Pokémon show their shiny HOME picture. "In these games" follows the exact form. A **Forms & genders** switch goes back to one slot per species.

### Changed
- **Clearer evolutions in every game's Pokédex.** Each line shows the whole family, for example *Pidgey at Lv. 18 > [Pidgeotto] at Lv. 36 > Pidgeot*. Every method is spelled out: level, item, friendship, trade and held item, move, time of day, the place in that game, party, gender, and more. It also says when a game can't do an evolution (for example Espeon/Umbreon in FireRed/LeafGreen, which have no clock).
- **The Serebii link goes to the right game.** It used to always open the Scarlet/Violet page. It now opens Serebii's Pokédex for that game's generation (LeafGreen → the Gen 3 page with FireRed/LeafGreen data).
- **FireRed/LeafGreen soft resets are faster.** The random 1–5 s wait on the title screen is gone. Tested on a real Switch: with the same timing on every reset, 14 resets in a row still gave 14 different Deoxys. A small random delay is still added automatically if the same Pokémon ever comes back.

### Fixed
- **Checkpoint saves on the Switch and the 3DS.** Checked against Checkpoint's own source and tested with real saves in its exact folder layout, for 15 games on both systems:
  - **Switch:** Checkpoint names Pokémon folders by title ID only (`0x0100F43008C44000 0x0100F43008C44000`), so **Legends: Z-A** backups weren't found. Z-A now has its title ID.
  - **DS cartridges in a 3DS** (Diamond to White 2) are now found by their game code (`IRBO POKEMON B`), in every region.
  - **3DS Virtual Console:** **Red, Blue, Gold and Silver** saves are now accepted (a Gen 1/2 save can't tell Red from Blue, or Gold from Silver), and **Yellow**'s long name ("Special Pikachu Edition") is recognised. This also fixes these saves in the normal save search.

## 1.0 (build 8)

### New
- **macOS and Linux versions.** The same ShinyForge with a new [Avalonia](https://avaloniaui.net) interface, built on the same code as the Windows version.
  - **macOS** (13+, Apple silicon and Intel): `ShinyForge.app` (zip, drag to Applications), plus a portable zip.
  - **Linux** (x64): a `.deb` package (Ubuntu / Debian / Mint, with a menu entry and the `shinyforge` command), plus a portable `.tar.gz`.
  - **Works there:** hunting with the FireRed/LeafGreen Python hunter and the 3DS bot, recording and shiny clips, the Pokédex window and trackers, Checkpoint saves, HOME export and Game Info, Living Dex, statistics, alerts, overlay and remote, backups, the system check, and wireless trades (pokeldn's macOS / Linux builds, ESP32-S3 on `/dev/ttyACM*` / `/dev/cu.usbmodem*`).
  - **Windows-only:** Excel tracker sync, SysBot.exe, the PKHeX program, 3DS Capture and Streamlabs.
- **Shared services work on all three systems:**
  - Data folders follow each system's conventions.
  - Recording uses AVFoundation on macOS, and V4L2 / X11 / PulseAudio on Linux.
  - Keep-awake uses `caffeinate` on macOS and `systemd-inhibit` on Linux.
  - FFmpeg and Python install with Homebrew on macOS; on Linux, ShinyForge shows the exact `apt` command.
  - pokeldn and esptool downloads are picked per system.
  - Alert sounds, web pages and folders open the native way.
- **Tests:** `tools/XTest` runs the shared services on macOS / Linux. On Ubuntu it passes, including:
  - recording the screen into segments;
  - reading and exporting saves;
  - finding Checkpoint saves;
  - downloading trackers;
  - installing and starting pokeldn and esptool.

  The macOS / Linux app can also save a screenshot of every page and window (`--screenshot`).

### Changed
- The Python hunter's window capture (vision mode) gives a clear message on macOS / Linux instead of failing; memory hunting works everywhere.

## 1.0 (build 6)

### Changed
- **One-file installer.** `ShinyForge-Setup.exe` is a single ~130 MB download again (no `.bin` parts). The Pokédex tracker spreadsheets are published as separate files in the `spreadsheets-1` release. The installer downloads the ones you don't have yet, each checked against its SHA-256; you can skip the step. Existing trackers are never overwritten.

### New
- **Download tracker** on a game's tracker card when its spreadsheet is missing (portable copies, a skipped installer download). It fetches just that game's tracker.

### Fixed
- The installer step of `build.ps1` failed when Windows' antivirus briefly held the new setup file. It's now simply rerun.

## 1.0 (build 4)

### New
- **Wireless trades and Mystery Gift (pokeldn).** On every Switch game page, **Wireless trades (pokeldn)** sets up and starts [pokeldn](https://github.com/Decryptu/pokeldn) by Decryptu. It trades with and sends Mystery Gifts to FireRed/LeafGreen, Let's Go, Sword/Shield, BD/SP, Legends: Arceus, Scarlet/Violet and Legends: Z-A on a real Switch, over local wireless, through an **ESP32-S3** board.
  - The first time, ShinyForge explains that an ESP32-S3 is needed and asks whether you have one.
  - It checks that the board is plugged in. It asks the board's firmware for its version and chip over pokeldn's serial protocol.
  - It checks whether the pokeldn app and esptool are installed and current.
  - With your OK, it downloads them from the official GitHub releases, verifies the SHA-256 checksums, and installs the radio firmware with Espressif's esptool.
  - Then it asks where your `prod.keys` is. Only the path is stored, in ShinyForge and in pokeldn's settings. The file is never copied.
  - pokeldn's full source is included as a git submodule (`external/pokeldn`, v0.65.5, AGPL-3.0).
  - pokeldn and esptool are listed in **Tools & Updates**, with update checks. A portable copy also finds them, and the firmware, in the Backup Tools folder.
- **Saves from Checkpoint.** **Find in Checkpoint** on every game page searches the SD card, on any drive, for Checkpoint's backups.
  - 3DS: `3ds/Checkpoint/saves/<unique ID> <title>/`. Switch: `switch/Checkpoint/saves/<title ID> <title>/`.
  - Games are matched by title ID (all 3DS and Switch titles, including every language of FireRed/LeafGreen on Switch), or by name.
  - ShinyForge warns first that you must save and back up yourself. On a rescan it offers to make a fresh backup first.
  - When there are several backups, you pick one.
  - The chosen backup is copied to `Documents\ShinyForge\Saves\<game>` and used from there. The SD card is never written to.
- **Switch IP at the start.** Like the 3DS, the Switch section asks for the console's IP address when you open it, once per run, pre-filled with the last one.
- **Gen 7 Pokédex trackers.** Sun, Moon, Ultra Sun, Ultra Moon, Let's Go Pikachu and Let's Go Eevee are now bundled and recognised automatically.

### Changed
- **Smaller updates.** The in-app updater downloads only the program files (`ShinyForge-Portable.zip`, about 150 MB) for both installed and portable copies. It keeps settings, spreadsheets, Checkpoint copies, Backup Tools and the hunter's `config.yaml`.
- **Installer in parts.** With the Gen 7 trackers the installer is over GitHub's 2 GB file limit, so it's split into `ShinyForge-Setup.exe` plus `ShinyForge-Setup-1.bin` and `-2.bin` (keep them in one folder).
- **Docs.** The user guide has a new chapter for wireless trades, a Checkpoint section, troubleshooting entries and credits. The README and credits were updated too.

### Fixed
- **Stop Python hunter** is no longer shown for Let's Go, Sword/Shield and BD/SP. Those games use SysBot, which is stopped in its own window.
- **Export** can no longer write a "Pokemon Home for…" folder next to a save on the SD card. Checkpoint saves are always copied to the PC first.
- Small clean-ups: an unused field in the update window, and a web server task now says explicitly that it isn't cancelled.

### Tests
- New self-tests:
  - pokeldn serial framing, byte-for-byte equal to pokeldn's own Python code, plus reading INFO, version and chip.
  - Checksums, firmware image versions, `prod.keys` checks and pokeldn settings.
  - A live install of pokeldn, its firmware and esptool, followed by starting pokeldn.
  - Checkpoint folder matching and copying on a fake SD card made from real saves.
  - Gen 7 tracker recognition and an Excel update of a copy.

### Platforms
- ShinyForge stays **Windows-only** for now. Its window toolkit (Windows Forms), Excel automation, capture-card recording and USB/COM handling are Windows technologies, so a macOS or Linux version would mean rewriting the whole interface. pokeldn itself has macOS and Linux builds on its [releases page](https://github.com/Decryptu/pokeldn/releases).

## 1.0 (build 1)
- First public release: shiny hunting (Switch FRLG hunter, SysBot routines, 3DS over Luma3DS), optional shiny RNG and auto-catch, recording and shiny clips, Pokédex tracker with per-game sprites, save export and Game Info, Living Dex planner, hunt statistics, Discord/ntfy alerts, stream overlay, phone remote, safety checks, automatic backups, user guide and in-app updates.
