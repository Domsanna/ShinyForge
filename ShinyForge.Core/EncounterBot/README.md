# Encounter bot (from Sys-EncounterBot.NET)

The Let's Go, Sword/Shield and Brilliant Diamond/Shining Pearl bots in this folder come from
[Sys-EncounterBot.NET](https://github.com/Manu098vm/Sys-EncounterBot.NET) 2.7.1 by Manu098vm and contributors, itself a
fork of [SysBot.NET](https://github.com/kwsch/SysBot.NET) by Kurt (kwsch) and contributors. They keep their license,
the **GNU Affero General Public License v3.0** ([LICENSE](LICENSE)); the rest of ShinyForge is GPL-3.0, which allows
combining the two (GPL-3.0 section 13).

Changes made for ShinyForge: namespace `ShinyForge.EncounterBot`; FRLG, Discord and the hub/WinForms parts left out;
`Compat.cs` connects the bots to ShinyForge's sys-botbase session (WiFi or USB) instead of SysBot.Base; updated to the
current PKHeX.Core API; System.Text.Json instead of Newtonsoft; the fossil count reads the treasure pouch directly; hooks
report encounters and finds to ShinyForge (`EncounterBotService`).

The egg, picnic egg, Shiny Minior and Alcremie bots (`Eggs`) and the Antique Sinistea bot (`Dens`) are ShinyForge's own.
The Antique Sinistea bot's way of skipping days follows the DenBot of
[ForkBot.NET](https://github.com/Koi-3088/ForkBot.NET) by Koi-3088 (AGPL-3.0); the den numbers were checked against
[pkTeraRaid](https://github.com/Insektaure/pkTeraRaid) and [PKHeX_Raid_Plugin](https://github.com/Leanny/PKHeX_Raid_Plugin).
