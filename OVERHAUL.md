# ShinyForge overhaul (branch `overhaul`)

Working notes for the complete overhaul the user asked for on 2026-11-29. This file is removed before the branch is merged.

## Goal (the user's words, summarised)

Make ShinyForge as clean, organized and smart as possible: no mistakes, no bugs. Where the program has two or more ways
of doing something, keep the best one and remove the others. Where an external program does something well, do it
better inside ShinyForge. Reorganize the app as needed.

## Decisions

- **One user interface:** Avalonia on Windows, macOS and Linux. The Windows Forms UI (`ShinyForge/UI`) is ported and then
  deleted. Windows-only features stay Windows-only (Excel trackers, Windows OCR, Streamlabs pipe, 3DS Capture audio...),
  but run inside the same Avalonia app.
- **Safety net:** baseline commit `6d805c1` on `main`; all work on branch `overhaul`, one local commit per stage.
  Nothing is pushed, merged or released until the user approves. **Version: 2.0.0** (the user's choice, 2026-11-29).
- **Testing:** offline SelfTest for every stage; live tests (Switch, capture card, controller board) allowed when nothing
  is running - always ask the user to close ShinyForge first, never kill it.

## Stages

### Stage 1 - shared services (both UIs keep working)
- [x] One capture-card reader: `HomeCapture` + `SwitchScreen` -> one shared, ref-counted reader per device
- [x] OCR and picture decoding move from the WinForms UI into Services (delegates set by the app), so Avalonia can use them
- [x] One HTTP helper (`WebClients`), one edit-distance helper, one JSON options object, one "start a process" helper
- [x] Split the biggest files by responsibility: `GamePage` (6 files), `HomeVision` (4), `HomeSorterRunner` (5) are partial
      classes, one file per section. `DependencyService` and `EventTradeBot` stay whole (one job each, under 1000 lines);
      `tools/SelfTest/Program.cs` stays one script of independent test blocks (test tool, not shipped)
- [x] Review every service for bugs (threading, disposal, error handling, timeouts, culture): one process runner with
      timeouts, safe file writes, broken settings kept, service events reach the UI through `Dialogs.Ui`

### Stage 2 - the Avalonia app runs on Windows
- [x] `ShinyForge.Desktop` multi-targets `net10.0` and `net10.0-windows10.0.19041.0`; Windows-only services compile in the
      Windows build
- [x] Builds and starts on Windows with every feature the Avalonia app already has

### Stage 3 - port every Windows-only screen
- [x] Feature-by-feature parity list (WinForms `GamePage` + forms vs Avalonia `GamePage` + windows)
- [x] HOME Box Sorter window + live console view + error report dialog
- [x] Event distribution trade bot window
- [x] FullDex window
- [x] Hunter output panel (embedded Python hunter console)
- [x] Streamlabs setup, 3DS controller window
- [x] Windows-only game-page parts (Excel trackers, Streamlabs, recording, etc.)
- [x] Render checks for every window (SelfTest, headless)

### Stage 4 - one app
- [x] Delete the Windows Forms UI; the Avalonia project becomes the app (`ShinyForge`)
- [x] `build.ps1`, installer, `build-unix.ps1`, GitHub Actions, SelfTest updated
- [x] User guide, README, CHANGELOG

### Stage 5 - verify
- [x] Every SelfTest mode passes (ui, homeplan, checkpoint, dexgames, stoptargets, huntprofiles, update, recheck,
      inputredirection - 177 checks)
- [ ] Live: FRLG hunt start/stop, HOME sorter dry run + swap test, recording + shiny clip, update check, event bot screen
- [x] Installed on the user's PC (2.0.0, backup of 1.6.0 in Programs\ShinyForge-backup-1.6.0) - the user tries it

## Log
- 2026-12-01 (user's request): smarter HOME sorter - already-sorted detection + ask before searching all boxes, missing list with game-save search (PKHeX), "What's missing?" from memory, fast re-scan by box icon prints (HomeVision.IconPrint/IconsMatch tuned on PA sprites: 245/245 shinies told apart), learned time estimates. SelfTest homeplan + ui pass; from-memory check verified on a copy of the real remembered boxes. Installed (2.0.0 test build, backup Programs\ShinyForge-backup-2.0.0-before-smart-home): "What's missing?" verified on the real data (163 GO-only spots reported as left out). Live (after the user checked the board): box 2 dry run read in ~2 min, the second dry run took it from memory in ~8 s with the same 28-swap plan. Console HOME Menu "Continue" screen handled (A). Also fixed on the way: saved numbers below a field minimum (First Box to Sort 1) are raised; a dimmed screen is woken with the stick nudge; NormalMode cycles ZL out of multi-select. Committed (user said so).
- 2026-12-01 (side session, user's request): drop-down pass - all ~20 checked (choices, selection, saved + used, lists readable). Fixed: 3DS hunt Mode / Walk and the tracker's Read from weren't remembered (new GameSettings fields); changing Read from with monitoring on now switches what's monitored; Record card choices are saved when changed, not only when a recording starts. Live-tested (Crystal). Committed (user said so).
- 2026-12-01 (side session, user's request): text overlap pass - the `ui` render now checks every text/control for overlaps, text spilling out of its box and things cut off by their card or the window, on every page and window at the normal and the smallest size (SelfTest fails on any). Fixed: top bar page name ran under Guide (now trims), game header text cut off (DockPanel), Record / HOME card boxes + Browse stuck out of their cards (`Skin.Field`), Settings labels ran into boxes (wrap), long drop-down choices trim, HOME sorter MinWidth 1220. Committed (user said so).
- 2026-12-01 (side session, user's report): buttons added to a `Skin.Wrap` row after it was made (Open in PKHeX, Open 3DS Capture...) touched their neighbour; `Wrap` now uses the panel's ItemSpacing/LineSpacing, manual per-button margins removed. Every screen re-rendered and checked; uncommitted until the user says.
- 2026-12-01 (FullDex side session): FullDex finds saves named after the ROM beside DS/GBA ROMs (local, SD card, Switch FTP via `ConsoleFtp.ReadStart` header reads), warns when its own save is missing/empty; SaveService pairs DS/GBA saves by the ROM beside them; SelfTest checks; live-tested (Black). Committed (user said so).
- 2026-12-01 (FullDex side session, user's go-ahead): mGBA saves for the Game Boy / Game Boy Color games - `MgbaService` (ROM header -> game, save beside the ROM, Switch over FTP), `MgbaWindow`, mGBA button on GB/GBC pages, SaveService pairs GB saves by the ROM beside them, SelfTest `mgba`; live-tested on the Switch (Crystal). Committed (user said so).
- 2026-11-29: stage 1 finished (file splits, bug review); all SelfTest modes pass; 2.0.0 installer built.
- 2026-11-29: stages 1-3 done; WinForms deleted; projects are now ShinyForge.Core (library) + ShinyForge (Avalonia app); SelfTest/XTest use the library; build.ps1 builds the new app.
- 2026-11-29: baseline committed, branch created.
