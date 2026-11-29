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
  Nothing is pushed, merged or released until the user approves. Version number: the user decides.
- **Testing:** offline SelfTest for every stage; live tests (Switch, capture card, controller board) allowed when nothing
  is running - always ask the user to close ShinyForge first, never kill it.

## Stages

### Stage 1 - shared services (both UIs keep working)
- [ ] One capture-card reader: `HomeCapture` + `SwitchScreen` -> one shared, ref-counted reader per device
- [ ] OCR and picture decoding move from the WinForms UI into Services (delegates set by the app), so Avalonia can use them
- [ ] One HTTP helper (`WebClients`), one edit-distance helper, one JSON options object, one "start a process" helper
- [ ] Split the biggest files by responsibility (`HomeVision`, `HomeSorterRunner`, `DependencyService`, `EventTradeBot`,
      `tools/SelfTest/Program.cs`)
- [ ] Review every service for bugs (threading, disposal, error handling, timeouts, culture)

### Stage 2 - the Avalonia app runs on Windows
- [ ] `ShinyForge.Desktop` multi-targets `net10.0` and `net10.0-windows10.0.19041.0`; Windows-only services compile in the
      Windows build
- [ ] Builds and starts on Windows with every feature the Avalonia app already has

### Stage 3 - port every Windows-only screen
- [ ] Feature-by-feature parity list (WinForms `GamePage` + forms vs Avalonia `GamePage` + windows)
- [ ] HOME Box Sorter window + live console view + error report dialog
- [ ] Event distribution trade bot window
- [ ] FullDex window
- [ ] Hunter output panel (embedded Python hunter console)
- [ ] Streamlabs setup, 3DS controller window
- [ ] Windows-only game-page parts (Excel trackers, Streamlabs, recording, etc.)
- [ ] Render checks for every window (SelfTest, headless)

### Stage 4 - one app
- [ ] Delete the Windows Forms UI; the Avalonia project becomes the app (`ShinyForge`)
- [ ] `build.ps1`, installer, `build-unix.ps1`, GitHub Actions, SelfTest updated
- [ ] User guide, README, CHANGELOG

### Stage 5 - verify
- [ ] Every SelfTest mode passes
- [ ] Live: FRLG hunt start/stop, HOME sorter dry run + swap test, recording + shiny clip, update check, event bot screen
- [ ] Installed on the user's PC (explorer.exe-launched installer copy), the user tries it

## Log
- 2026-11-29: baseline committed, branch created.
