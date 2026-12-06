# SwitchProbe

Developer tool for finding and checking the memory offsets ShinyForge reads from Switch games (the encounter viewer,
the hunts). It uses ShinyForge's own sys-botbase connection (`SysBotSession`), so whatever works in the app works here.

```
dotnet build tools/SwitchProbe -c Release
tools/SwitchProbe/bin/Release/net10.0-windows10.0.19041.0/SwitchProbe.exe info
```

The commands and their options are listed at the top of `Program.cs`. The usual workflow for a new pointer:

1. `scan <from> <to> --species N` - where the Pokémon is right now (encrypted or decrypted copies).
2. `ptrdump <ranges> --out a.bin` - one snapshot of every pointer (about 25 minutes for 3 GB over WiFi).
3. Change the situation (another battle, another box...), `scan` again, `ptrdump --out b.bin`.
4. `ptrpath --map b.bin --targets <now> --map2 a.bin --targets2 <before>` - only the chains that work in BOTH.
5. `check <file>` / `dump <chain>` - confirm live.

What it handles for you (sys-botbase-cpp 3.33 quirks): one client at a time (reconnects are retried; close ShinyForge's
encounter viewer first), `pointerAll` hanging on a null pointer (chains are walked with single reads), big reads jamming
it until the Switch restarts (reads are at most 10 x 0x500 per request), unused memory reading as zeros (skipped).
Long commands tap B every 3 minutes so the Switch doesn't fall asleep.

Read only, except `tap`, `stick`, `awake` and the B taps of long commands.

## Scarlet / Violet 4.0.0 notes (December 2026)

- The battle opponent is rebuilt in a new place for most battles; no chain (up to 9 steps, a slot allowed to move) reached
  it in two different battles. The encounter viewer therefore relies on the Overworld save block, which the game
  refreshes on every autosave (after each battle) and which holds every Pokémon spawned around the player.
- Pointers from the main module's data into the heap are all in main+0x47xxxxx; the heap objects are in 0x4650000000-0x4680000000.
