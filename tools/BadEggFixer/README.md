# Bad Egg Fixer

Opens a Pokémon save file, finds the Bad Eggs in the party and the boxes, and fixes them. A program of its own: one `.exe`, it doesn't need ShinyForge.

1. Drop your save file on the window (or press **Open a save file…**).
2. Every Bad Egg is listed with what's wrong with it. Each one is set to what usually works best; change it if you like:
   - **Restore it**: the Pokémon is still there, and becomes itself again.
   - **Remove it** / **Clean up**: nothing usable is left, or the slot is really empty.
   - **Leave it**.
3. Press **Fix this save file**. The save from before is first copied to `Documents\Bad Egg Fixer\Backups`. Or press **Save a fixed copy…**.

The fixed save is opened and checked again before anything is written.

## Which games

| Games | |
|---|---|
| Ruby / Sapphire to Legends: Z-A, every main game between them, and the Switch versions of FireRed / LeafGreen | Checked and fixed |
| Pokémon Box, Battle Revolution, My Pokémon Ranch | Should work, never tried on a real save |
| Generation 1 and 2, Stadium, Colosseum, XD | These have no Bad Eggs; the program says so |

ROM hacks often store Pokémon in their own way. When more than half of them look bad, everything is set to **Leave it**.

## What it can bring back

A game shows a Bad Egg when a Pokémon's checksum doesn't match its data.

| What happened | Result |
|---|---|
| Only the Bad Egg mark is set | Restored exactly |
| The ID number is damaged in one half (Generation 3: or the Trainer's ID; 4 and 5: the checksum) | Worked out again with the checksum; restored exactly |
| A Generation 3 game already turned it into an Egg | Undone |
| A few bytes changed | Restored, but the program can't tell which value changed: check it in the game |
| Overwritten with something else | Can only be removed |
| An empty slot with a wrong checksum (in the boxes, or behind your last party member), or counted as a party member | Cleaned up, nothing is lost. PKHeX shows these as normal empty slots |

It looks only at the party and the boxes, not at the Day Care or other places.

## Building and testing

    dotnet publish tools/BadEggFixer -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o dist/BadEggFixer

`tools/BadEggFixer.Test` damages real saves in memory (the files are only read) and checks the repairs:

    dotnet run --project tools/BadEggFixer.Test -c Release -- <folders or save files>

Made with [PKHeX.Core](https://github.com/kwsch/PKHeX) and [Avalonia](https://avaloniaui.net).
