# Privacy

ShinyForge runs on your computer. It has no account, no analytics, no telemetry and no advertising.

**This program will not transfer any information to other networked systems unless specifically requested by the user
or the person installing or operating it.**

Below is everything ShinyForge connects to, and why.

## Things you turn on or start yourself

| What | Connects to | What is sent |
| --- | --- | --- |
| Your consoles (hunting, save export, HOME tools) | The Switch / 3DS IP address you enter, or the controller board on a USB port | Commands for the console. Nothing leaves your network. |
| Notifications (Settings → Notifications) | The Discord webhook and/or [ntfy](https://ntfy.sh) server you enter | The alert text (for example "Shiny found: Pikachu"), and on Discord also a picture of the game or the shiny clip when there is one. Off until you enter an address. |
| Stream overlay / phone remote (Settings) | A small web server on your PC that phones on your own network can open (PIN protected) | Hunt statistics and a picture of the game. Off until you turn it on. |
| Error reports | GitHub, in your web browser or through the [GitHub CLI](https://cli.github.com) | Only when you choose to report a problem, and you can always read and edit the report before it is sent. The system check opens it as a new GitHub issue in your browser. The HOME Box Sorter shows you the whole report, which can include the last lines of its run log and of ShinyForge's log. When you press **Send to GitHub**, it is posted right away from your GitHub account if the GitHub CLI is signed in on your PC; otherwise it opens in your browser. Reports are public. Your user name, PC name, folders, IP and e-mail addresses are removed first, and trainer names and IDs from the sorter's run log. |
| Feature suggestions (Suggest a feature, in the sidebar) | GitHub, in your web browser or through the [GitHub CLI](https://cli.github.com) | The text you type and ShinyForge's version, only when you press **Send to GitHub**. It is posted right away from your GitHub account if the GitHub CLI is signed in on your PC; otherwise it opens in your browser. Suggestions are public, and your text is sent exactly as you typed it. |
| Installing tools ShinyForge needs | The tool's official download page (for example FFmpeg, Python, PKHeX, sys-botbase, 3DS Capture, Streamlabs) | A normal download request. Only when you click to install that tool. |
| RetroAchievements (Achievements → RetroAchievements) | [retroachievements.org](https://retroachievements.org) | Your RetroAchievements user name and Web API key, to read your progress. Only after you link your account; the key is kept in your settings on this PC. |
| Pokémon pictures and data | GitHub (PokeAPI sprites, ShinyForge's console frame pictures), NuGet (PKHeX.Core) | A normal download request, when you open a feature that needs them. |
| The Play tab's emulator (Game Boy to DS games) | [libretro's build server](https://buildbot.libretro.com) | A normal download of RetroArch and its cores, when you set up the Play tab. |
| Signing in to RetroAchievements on the Play tab | [retroachievements.org](https://retroachievements.org), from ShinyForge and the emulator | Your user name and password, once. Only the login token it gives back is kept on this PC. While you play, the emulator sends which game you play and the achievements you unlock. |
| Asking the User Guide a question (its search box) | [jsDelivr](https://www.jsdelivr.com) and [Hugging Face](https://huggingface.co), from your web browser | A normal download of the small language model (about 25 MB, once; your browser keeps it). What you type is matched on your PC and never sent anywhere. Without the internet the search still works by matching words. |

## Automatic

| What | Connects to | What is sent |
| --- | --- | --- |
| Update check (at start and about once an hour) | GitHub (ShinyForge's releases and those of the tools it uses), NuGet, and Windows Package Manager (winget) for installed tools | Normal requests for the latest versions. No personal data. ShinyForge and the tools are only updated when you agree. Turn it off in Settings → Updates → "Check for updates at start and every hour". |
| Updated without asking, by the same check | NuGet / GitHub (the PKHeX.Core library, or its nightly build if you chose that in Settings), GitHub (Project Pokémon's [Event Gallery](https://github.com/projectpokemon/EventsGallery), for the trade bot's event files) | Normal download requests. A new PKHeX library is tested on your saves first and only used if it reads them the same; the event files only replace files ShinyForge put there itself. |

DexTracker runs on a server on your own PC (`127.0.0.1`) and is not reachable from other computers. While it's open, your browser
loads its Pokémon pictures from [Serebii](https://www.serebii.net) and [Bulbagarden](https://archives.bulbagarden.net). Only if you use its **Sync with another device**, it
connects to [PeerJS](https://peerjs.com)'s public server to find your other device and sends your savefile to it.

## Third parties

The services above have their own privacy policies: [GitHub](https://docs.github.com/site-policy/privacy-policies/github-general-privacy-statement),
[Discord](https://discord.com/privacy), [ntfy](https://ntfy.sh/docs/privacy/), and the sites of the tools you choose to install.
