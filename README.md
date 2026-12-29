# Valley Duo

Play the PC version of **Stardew Valley** on Android, with SMAPI mods, Steam Cloud saves and a proper second screen for dual-screen handhelds.

**[Download the latest version](https://github.com/1738cordless/ValleyDuo/releases/latest)**

> This is a personal project I made for my own handheld. It's on GitHub mainly so the app can update itself. It's unofficial, you need your own copy of Stardew Valley for PC, and no game files are included here. Stardew Valley is made by ConcernedApe.

## What it does

- **Runs the PC game.** Stardew Valley 1.6.15, with SMAPI 4 for mods.
- **Gets your game from Steam.** Sign in with the Steam account that owns it, or import a folder you already have.
- **Finds and installs mods.** Browse Nexus Mods in the app, see which other mods each one needs, and switch mods on or off.
- **Looks after your saves.** Sync with Steam Cloud and restore backups. You're warned before a save is replaced.
- **Uses both screens.** Your clock, energy, bag, map, chests, shops and more move to the second screen.
- **Works with touch or a controller.** Tap to move, use the on-screen joypad, or play with buttons. Vibration can be turned off.
- **Explains errors.** The log page says what went wrong in plain words and what to try.

## What you need

- A 64-bit ARM device with Android 8.0 or newer
- Stardew Valley for PC, version 1.6.15
- A dual-screen handheld if you want the second-screen features. Everything else works on one screen.

Valley Duo is mainly made for the Retroid Pocket Duo.

## Getting started

1. Download the `.apk` file from the [latest release](https://github.com/1738cordless/ValleyDuo/releases/latest) and open it on your device. Android may ask you to allow installs from your browser.
2. Open Valley Duo, allow file access when it asks, and sign in with Steam, or import your game files. If you use Cinderbox, you can copy your game, saves and mods from it.
3. Press **Play**.

Updates show up inside the app. Installing one keeps your game, saves and mods.

Valley Duo is still early, so back up any farm you care about.

<details>
<summary>Where your files are kept</summary>

Everything is in `/storage/emulated/0/ValleyDuo/`:

| Folder | What's in it |
|---|---|
| `desktop/GameFiles` | The game |
| `desktop/Mods` | Your mods |
| `desktop/Saves` | Your farms |
| `valleyduo-internal/backups` | Save backups |
| `valleyduo-internal/logs` | Logs, useful when reporting a problem |

</details>

## Found a problem?

This is a personal project, so I can't promise support, but you can [open an issue](https://github.com/1738cordless/ValleyDuo/issues). Please don't take Valley Duo problems to Cinderbox or to mod authors.

## Made with AI

Heads up: this project was made using AI. I come up with the ideas and test it on my handheld, and AI writes most of the code. Just so you know what you're looking at.

## Credits

**[Cinderbox](https://github.com/Ekyso/Cinderbox) by Ekyso and the Cinderbox team** inspired Valley Duo and is the platform it's built on. Valley Duo uses Cinderbox's versions of SMAPI, MonoGame and the Android runtime, and its Essentials mod pack. Go check it out on [Nexus Mods](https://www.nexusmods.com/stardewvalley/mods/43278). Valley Duo is a separate project, and the Cinderbox team isn't involved in it.

Thanks also to:

- **ConcernedApe** for [Stardew Valley](https://www.stardewvalley.net/)
- **Pathoschild** and contributors for [SMAPI](https://smapi.io/)
- **Hung** for [Thor Dual Screen](https://github.com/hung-eggie-do-covergo/stardew-thor-dual-screen), which the second-screen mod is based on
- **ObfuscatedVoid** for [Cinderbox Companion](https://github.com/ObfuscatedVoid/Cinderbox-Companion), another inspiration
- **amn-96** for ideas from Stardual Valley and SVDualScreen

Everything else is listed in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt), and in the app under Settings > Credits & Licenses.

## License

The launcher is under the [MIT License](LICENSE). The second-screen mod in `src/ValleyDuo.Mod` is under [GPL-3.0](src/ValleyDuo.Mod/LICENSE). Parts made by other people keep their own licenses.
