# Valley Duo

A native **.NET 10 Android** launcher for **Desktop Stardew Valley (1.6.15)** with full **SMAPI 4** PC mod compatibility, integrated **Steam Game Downloader & Steam Cloud Save Sync**, **Nexus Mods Browser & Archive Installer**, **Essential Controls & Touch Fixes Pack**, and our bundled **Valley Duo Dual-Screen Companion** mod.

> **Disclaimer**: Unofficial community project. Stardew Valley is developed and published by ConcernedApe. A legitimate copy of PC Stardew Valley is required. No copyrighted game assets are included in this repository.

## Key Features

- **Zero-Conflict Package & Directory**: Uses package ID `com.cordless.valleyduo` and external storage folder `/storage/emulated/0/ValleyDuo/` — installs cleanly alongside Cinderbox (`com.game.cinderbox`) and Play Store Stardew Valley, with optional **one-tap import** of GameFiles & Saves from Cinderbox.
- **Bundled Valley Duo Dual-Screen Companion (`Mods/ValleyDuo`)**: Automatically moves Clock, Gold, Energy, Health, Buffs, Toolbar, Almanac, Bag, Map, Farm, People, Journal, Crafting, Skills, Chests, Shops, and Title Screen onto Display 2 on dual-screen handhelds (Retroid Pocket Duo, AYN Thor, external displays), with a built-in Dual-Screen Hub in the launcher to edit `config.json` visually. Stays gracefully dormant on single-screen phones/handhelds.
- **Full SMAPI 4.5.2.5 + Cinderbox Pack Compatibility**:
  - Runs PC mods via SMAPI for Cinderbox (reporting Linux platform + Cecil BCL facades + patched MonoGame, OpenAL Soft, SkiaSharp, and Mono runtime).
  - Full compatibility bridge for the **Essential Controls & Touch Fixes Pack**: `CinderTap`, `LetMeRemap`, `UIInfoSuite2Redux`, `SoManyElements`, `SoManyToolbars`, `SoManyButtons`, and all 11 `Cinderbox Essentials` mods (`HorseHitbox`, `FishingBar`, `ElevatorScale`, `ZoomRange`, `BetterShippingMenu`, `BetterShopMenu`, `CarpenterTouch`, `CaveLevels`, `DayTimeMoneyBox`, `Tooltips`, `BetterKeyboard`).
  - Unified touch-to-mouse, same-slot guarded hold-to-split & bait attach/detach, pinch-to-zoom, customizable Virtual Joypad (auto-hides when a physical controller connects), and Back-button-closes-menu fix.
- **Built-in Steam Downloader & Steam Cloud Save Sync**: Sign in once with Steam (2FA / Steam Guard / Mobile Approval) to download PC Stardew Valley files (AppID `413150`) AND sync your saves bi-directionally with Steam Cloud (with timestamp conflict detection and automatic pre-sync backups).
- **Mod Browser & Manager**: Browse Nexus Mods (Curated Essentials, Trending, Recently Updated, New, Search by Name/ID), install `.zip`/`.7z`/`.rar` archives with smart config preservation, toggle mods on/off, detect missing dependencies, and view instant mod updates from SMAPI logs.
- **Bulletproof In-App Updater**: Checks `https://github.com/1738cordless/ValleyDuo/releases` on launch and on demand, verifies SHA-256 integrity and `com.cordless.valleyduo` package ID before installing via Android `FileProvider` — zero package conflicts.
- **Isolated `:game` Process**: Cleanly frees all MonoGame GL contexts, OpenAL audio streams, and SMAPI statics on exit, dropping straight back into the launcher without stuck music or force-closing.

## Directory Layout on Android

```
/storage/emulated/0/ValleyDuo/
├── desktop/
│   ├── GameFiles/          # PC Stardew Valley DLLs & Content/
│   ├── Mods/               # SMAPI mods (includes bundled ValleyDuo/ & Essential Pack)
│   └── Saves/              # Stardew Valley save folders
├── smapi-internal/         # SMAPI 4.5.2.5 + Harmony + Cecil patch-deps
└── valleyduo-internal/
    ├── config.json         # Launcher settings
    ├── logs/               # SMAPI-latest.txt
    ├── stubs/              # Steamworks.NET, GalaxyCSharp, TextCopy stubs
    ├── themes/             # Editable JSON UI themes
    └── backups/            # ZIP save backups
```
