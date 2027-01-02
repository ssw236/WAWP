<p align="center">
  <img src="WAWP/Assets/logo.png" alt="WAWP logo" width="96" height="96">
</p>
<h1 align="center">WAWP</h1>
<p align="center"><b>Who Are We Playing?</b></p>
<p align="center">See every player's rank, peak and recent form in your VALORANT match, while you're still in agent select.</p>
<p align="center">
  <a href="https://github.com/ssw236/WAWP/releases/latest/download/WAWP-Installer.exe"><img alt="Latest release" src="https://img.shields.io/github/v/release/ssw236/WAWP?label=download&color=6E8BFF"></a>
  <img alt="Downloads" src="https://img.shields.io/github/downloads/ssw236/WAWP/total?color=6E8BFF">
  <img alt="License" src="https://img.shields.io/github/license/ssw236/WAWP?color=6E8BFF">
</p>

![Live 8–5 scoreboard with WAWP Scores, peak acts and recent results](Screenshots/match.png)

## What it shows

For everyone in your match, and for your party while you're in the lobby:

- **Rank:** current rank and RR, peak rank, and the ranks from the last few acts
- **This act:** wins and losses, and the win rate
- **Recent form** shows K/D, headshot percentage, ACS and the last five results. In game, hover a result for the agent and match details, or click the player to see all five games.
- **Parties:** who queued together, shown as matching colours behind their portraits
- **Badges:** players you've had on your team or against you before, and possible smurfs (a fresh account with a good K/D and few paid skins, or a new account with a high rank, aim or win rate)
- **Skins:** each player's Vandal and Phantom
- **Names** link to public Tracker profiles. Hidden names stay hidden.

### WAWP Score

Post-match scoreboards rate each player on that match alone. Hover the crown for the four metrics. Deathmatch and Team Deathmatch omit the rating. Older saved matches without round data show a dash until the match syncs again.

Map artwork is cached as 1920×1080 WebP. WAWP converts existing downloads locally and checks each replacement before retiring the old map files.

In agent select and in game, hover the crown for a breakdown of the current competitive act. Your own rating appears once all ranked games for the act are available. An ellipsis means the sync is incomplete. WAWP fills in older games in the lobby. Other players' scores use available current-act games and show an asterisk when coverage is partial. A dash means no usable ranked rounds are available yet.

WAWP saves your per-match round totals locally in `%LOCALAPPDATA%\WAWP\score-*.json` so it can resume after a restart. The cache is separate for each account and act. It contains no player names or raw match responses.

The score follows the method of Tracker Score, from 0 to 1,000. Each stat is ranked against all players, then weighted:

| Metric | Most points |
| --- | ---: |
| Rounds won | 150 |
| KAST (3-second trades) | 300 |
| Average combat score | 300 |
| Damage dealt minus damage received per round | 250 |

Tracker doesn't publish its tables, so WAWP's were worked out from scores it shows. Expect a match to land within a few points of Tracker, and now and then up to about 20 away. WAWP isn't affiliated with Tracker Network.

KAST counts a round once if the player got a kill or assist, survived, or a teammate killed their killer within five seconds. Grades start at 800 for S, 600 for A, 400 for B and 300 for C. Lower scores receive D.

Click a recent match in a player's ranked list or in-game details to open its scoreboard. The result and round history follow the selected player's team. Opening the board uses the match already loaded.

With VALORANT closed, click any of your last five synced matches to open its full scoreboard. WAWP saves scores and available Riot IDs for the last synced account in `%LOCALAPPDATA%\WAWP\recent-games.json`. Anyone using the same Windows account can view them. Click a Riot ID to open Tracker in your browser. The scoreboard works offline, and Tracker needs an internet connection.

It works in every game mode, refreshes by itself, and is translated into 15+ languages.

## Screenshots

These screens use sample matches. Select an image to view it at full size.

![Custom lobby with both teams side by side](Screenshots/custom-lobby.png)

| Lobby | Agent select |
|:---:|:---:|
| ![Party cards with peak ranks and acts](Screenshots/lobby.png) | ![Live picks, map and countdown on Haven](Screenshots/agent-select.png) |
| **Recent matches** | **Saved scoreboard** |
| ![Five recent matches available offline](Screenshots/offline.png) | ![Scoreboard with Riot IDs, ranks and round results](Screenshots/offline-scoreboard.png) |
| **Player details** | **Settings** |
| ![Expanded player row with recent games and weapon skins](Screenshots/player-details.png) | ![Windows startup, notifications and update preferences](Screenshots/settings.png) |

## Install

1. Download [the installer](https://github.com/ssw236/WAWP/releases/latest/download/WAWP-Installer.exe).
2. Run it. If Windows says "Windows protected your PC", click **More info**, then **Run anyway**.
3. Open WAWP and start VALORANT. WAWP picks up the game, your party and your match by itself.

You only install once. WAWP keeps itself up to date: a new version downloads in the background and starts the next time you open WAWP, never in the middle of a match. You can turn that off in Settings.

You need 64-bit Windows; the installer adds the .NET it needs.

In **Settings → General**, turn **Start with Windows** on or off to control whether WAWP launches at sign-in. **Start minimized** opens WAWP in the system tray on any launch. Click the tray icon or open WAWP again to bring up the window. **Close to the system tray** controls what happens when you close the window.

### Coming from NOWT?

Install WAWP over it. It upgrades NOWT in place, swaps its shortcuts for WAWP's, and keeps your settings.

## Where it came from

WAWP started as a fork of [NOWT](https://github.com/pwall2222/NOWT) by PWall, which carried on [WAIUA](https://github.com/Soneliem/WAIUA) by Soneliem. It's now its own project and doesn't take pull requests.

## Built with

- [WPF](https://learn.microsoft.com/dotnet/desktop/wpf/) on [.NET 10](https://dotnet.microsoft.com/)
- [RestSharp](https://restsharp.dev/), [System.Text.Json](https://learn.microsoft.com/dotnet/api/system.text.json) and the [MVVM Toolkit](https://learn.microsoft.com/dotnet/communitytoolkit/mvvm/)
- [Inno Setup](https://jrsoftware.org/isinfo.php) with [InnoDependencyInstaller](https://github.com/DomGries/InnoDependencyInstaller) for the installer
- [Font Awesome](https://fontawesome.com/license) icons

## Thanks

- [techchrism](https://github.com/techchrism/valorant-api-docs) for documenting VALORANT's endpoints
- [Valorant-API.com](https://valorant-api.com/) for agent, map, rank and skin images
- The [VALORANT App Developers](https://discord.gg/a9yzrw3KAm) Discord

## Disclaimer

WAWP isn't associated with or endorsed by Riot Games. Riot Games and all associated properties are trademarks or registered trademarks of Riot Games, Inc. WAWP only shows what Riot's own game client makes available while you play.
