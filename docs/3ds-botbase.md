# 3ds-botbase (the first design, replaced by ShinyForge Link)

> **Replaced.** This is the design from before [ShinyForge Link](../ThreeDS/sflink), the 3DS module ShinyForge comes with since 2.2.
> The Link is a separate sysmodule that hands its button presses to Rosalina, so the fork of Luma3DS described here wasn't needed.
> The page is kept for its background; the Link's own commands are in `ThreeDS/sflink/source/main.c`.

The idea: a sys-botbase for the 3DS, so ShinyForge controls a 3DS as reliably as a Switch.

## Why

Rosalina's InputRedirection (what ShinyForge uses today) sends the whole controller over UDP many times a second:

- nothing confirms delivery: a lost packet is a missed press, a late one holds a button too long;
- press length depends on WiFi and the PC, so a press can't be exactly N frames (RNG and soft-reset hunts need that);
- if the connection drops, nothing on the 3DS lets the buttons go.

ShinyForge 2.0 softens this from the PC side (every change sent several times, the current state re-sent every 50 ms so a lost
"release" is corrected within 50 ms), and it already reads encounters from RAM through Rosalina's debugger (GDB, port 4000)
instead of guessing from video. Exact timing and a console-side watchdog need code on the 3DS.

## Where it has to live

Rosalina's input redirection binds to the 3DS's own WiFi address and writes into a buffer inside Rosalina that its HID hooks
read (`sysmodules/rosalina/source/input_redirection.c`, `hidData`). A separate sysmodule can't write that buffer, and sending
UDP to Rosalina from the same console isn't something Rosalina expects. So the reliable place is **inside Rosalina**: a
"botbase" thread next to the input-redirection thread, writing `hidData` directly - a small fork of Luma3DS (GPL-3.0).

Alternative: rehid (an open-source HID module rewrite that already supports input redirection) as the base.

## Protocol (sys-botbase style, TCP, one line per command, port 6000)

| Command | Reply | |
|---|---|---|
| `press A 3` | `ok` when done | hold A for 3 frames, then release (frames counted by the 3DS) |
| `hold DPAD_UP 30` / `release DPAD_UP` | `ok` | |
| `touch 160 120 5` | `ok` | tap the bottom screen for 5 frames |
| `cpad 1.0 0.0 20` | `ok` | circle pad |
| `batch` ... `end` | `ok` after the last | a whole soft-reset routine, run on the 3DS's timing |
| `peek <pid|game> <address> <size>` | hex bytes | read game memory |
| `poke <pid|game> <address> <hex>` | `ok` | write game memory |
| `ping` | `pong` | heartbeat: no command or ping for 500 ms → every button released |

Button names as in ShinyForge's `InputRedirection` (A, B, X, Y, L, R, ZL, ZR, START, SELECT, DPADUP..., HOME, POWER).

## What's needed to build and test it

- devkitPro (devkitARM + libctru + makerom/firmtool) to build Luma3DS's `boot.firm`. devkitPro's servers refuse connections from
  the development PC's network (HTTP 403, 2026-11-29); GitHub Actions can build it with devkitPro's Docker image.
- A real 3DS with Luma3DS for testing. A custom `boot.firm` replaces the bootloader's payload: keep the official `boot.firm`
  backed up on the PC so the SD card can be put back if anything goes wrong.

## ShinyForge side when it exists

`Bot3DS` asks for 3ds-botbase on port 6000 first and falls back to InputRedirection + GDB, the way the Switch side falls back
from sys-botbase-cpp features.
