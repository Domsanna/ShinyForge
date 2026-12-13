# ShinyForge events

Event cards that every ShinyForge user's Trade bot gets, for events that **aren't in Project Pokémon's Event Gallery**
(github.com/projectpokemon/EventsGallery). The gallery is downloaded too and stays the main source.

ShinyForge checks this folder with its update checks (at start and every hour). New or changed cards are downloaded into
the user's event files folder, in the game's folder, inside `ShinyForge Events`. Cards removed here are removed there.

## Adding a card

Put the wonder card file in this folder or in a sub folder (one per game is easiest: `events/Legends Z-A/...`). The card
type decides the game:

| Card | Game |
| --- | --- |
| `.wa9` | Legends: Z-A |
| `.wc9` | Scarlet / Violet |
| `.wc8` | Sword / Shield |
| `.wb8` | Brilliant Diamond / Shining Pearl |
| `.wa8` | Legends: Arceus |
| `.wb7` | Let's Go, Pikachu! / Eevee! |
| `.wc7` / `.wc7full` | Sun / Moon / Ultra Sun / Ultra Moon |
| `.wc6` / `.wc6full` | X / Y / Omega Ruby / Alpha Sapphire |
| `.pgf` / `.wc5full` | Black / White / Black 2 / White 2 |
| `.pcd` / `.pgt` / `.wc4` | Diamond / Pearl / Platinum / HeartGold / SoulSilver |

Other files (like this README) are never downloaded. A card PKHeX can't make legal is listed in the Trade bot but never
traded, so check a card in PKHeX before adding it.
