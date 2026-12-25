# Ready Or Not Trainer

TOC is a trainer and mod tool for **Ready or Not** on Windows. It runs next to the game in its own window, with 118 mods, a live map of the mission and a quick menu you can open in game.

![The live map with a suspect selected](docs/images/map.png)
*The live map with a suspect selected, on a sample building.*

**[Download the installer](https://github.com/TheUnknownMurda/Ready-Or-Not-Trainer/releases/latest)** (Windows 10 or 11, 64-bit, Steam version of the game)

Tested in real missions with the game update of December 23, 2026 (Steam build 27084019).

> TOC speaks English and French. It follows the language of Windows, and you can change it in **Settings**. Mission, objective and weapon names come from the game, in the language of the game.

## Install

1. Download `Ready-Or-Not-Trainer-Setup.exe` from the [latest release](https://github.com/TheUnknownMurda/Ready-Or-Not-Trainer/releases/latest) and run it. There is nothing else to install, and it does not ask for administrator rights.
2. Start TOC and the game, in any order. TOC connects by itself.
3. Turn on the mods you want. They act at once and come back the next time you play.

The installer is not signed, so Windows SmartScreen may show "Windows protected your PC". Click **More info**, then **Run anyway**. You can compare the file with the SHA-256 given in the release notes.

To update, run the new installer over the old version. Your settings are kept.

## What it can do

| Page | Mods |
| --- | --- |
| **Map** | The building draws itself, floor by floor, with suspects, civilians, officers, doors, traps and evidence. Click anything to act on it: cuff, knock out, open, unlock, disarm, go there, send the squad. |
| **Missions** | Start any mission in any mode. For the current one: complete objectives, collect evidence, report everything, finish, no time limit, respawn, restart, return to the station. |
| **Operator** | God mode, heal, immunity to stuns and gas, invisible to the AI, speed, fly through walls, jump, gravity, character size, teleport, third-person view, night vision, knockout melee. |
| **Arsenal** | Infinite ammo and gear, no recoil, perfect accuracy, damage, fire rate, full auto, armor-piercing bullets, reload and aiming speed, instant weapon swap, instant cuffing, get any weapon loaded in the level. |
| **Suspects and civilians** | Force surrender, freeze, slow down, resize, spawn, cuff, knock out, disarm, weaken, gather, go to the next one left. |
| **Squad** | Invincible officers, infinite ammo, heal, bring here, speed, orders, and Commander mode tools for stress, availability and traits. |
| **Doors and traps** | Open, close, lock or unlock every door, remove wedges, disarm traps once or automatically. |
| **World and image** | Time speed, slow motion for the others, pause, brighter nights, no fog, sharpness, frame rate limit, render scale, hide the HUD, mute the music. |
| **Vision** | Boxes around people, traps, evidence and doors through walls, radar, warning when a suspect spots you, center dot. |
| **Difficulty** | Damage, fire rate, toughness, sight and hearing of suspects, their will to surrender, extra suspects. |
| **Saves** | Copy and restore your progress. TOC also makes a copy by itself each time it finds the game. |
| **Game mods** | Install, turn off and remove `.pak` mods. |

![The operator page](docs/images/operator.png)

## In game

| Key | Action |
| --- | --- |
| `Insert` | Open the quick menu over the game (arrows, Enter, Esc) |
| `End` | Turn off every mod at once |

Click **Shortcut** next to a mod to give it a key of its own.

The boxes, the radar and the quick menu need the game to run in **borderless** window mode (Video options).

![Boxes through walls and the radar, in a mission](docs/images/overlay.jpg)
*Boxes through walls and the radar in a real mission, with the French interface.*

## Good to know

- **Solo or host only.** Gameplay mods are blocked when you join someone else's game.
- **Steam achievements are blocked while TOC is open**, because an achievement cannot be taken back. Keep TOC open until the mission is over. To earn achievements, play without TOC or turn off "Protect my Steam achievements" in the settings.
- **A mission finished with mods is saved like any other.** Turn on "Stay in the mission" to stop missions from ending, or restore a copy from the Saves page with the game closed.
- **No game file is changed**, except the `.pak` mods you install yourself from the "Game mods" page. Close TOC and the game is back to normal.
- **After a game update**, some mods may stop working until TOC is updated. The log at the bottom right lists what failed.
- TOC sends nothing over the network.

Settings, maps and save copies are in `%LOCALAPPDATA%\TOC`.

## Uninstall

Windows **Settings > Apps > Installed apps > Ready or Not Trainer (TOC) > Uninstall**. Your settings and save copies stay unless you tick the box that removes them. The game and your progress are not touched.

## Build from source

You need Windows and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```powershell
dotnet run --project src/Toc.App            # run the tool
dotnet run --project tests/Toc.Tests        # run the checks that do not need the game
powershell -ExecutionPolicy Bypass -File installer/build.ps1   # build dist/Ready-Or-Not-Trainer-Setup.exe
```

| Folder | Content |
| --- | --- |
| `src/Toc.Core` | Reading the game's memory, Unreal Engine reflection by name, and every mod |
| `src/Toc.App` | The window, the live map and the in-game overlay (WPF) |
| `src/Toc.Probe` | Console used to explore the game and to test the mods in a real mission |
| `native` | The small piece of assembly that runs calls on the game's own thread |
| `installer` | The installer and its build script |

Mods find classes, functions and fields by name at run time instead of using fixed addresses, so most of them should survive game updates.

Texts are written in French in the code. Their English version is in `src/Toc.Core/Langues/en.json`, and the checks fail if one is missing.

## Disclaimer

This is an unofficial fan project, not affiliated with or endorsed by VOID Interactive. Ready or Not is a trademark of its owner. Use it at your own risk, and only in your own games.
