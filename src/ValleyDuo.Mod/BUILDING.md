# Building the second-screen mod

`scripts/build-release.ps1` builds this mod and packs it into the app, so you only need this to build it alone.

Needs the .NET 10 SDK. Put these reference DLLs in `.refs/mod` at the top of the repository (they aren't included, as
they belong to others):

- from the Android app: `Mono.Android`, `Mono.Android.Runtime`, `Java.Interop`, `MonoGame.Framework`
- from your game: `Stardew Valley`, `StardewValley.GameData`, `xTile`
- from SMAPI: `StardewModdingAPI`, `SMAPI.Toolkit.CoreInterfaces`, `0Harmony`

Then, from this folder:

    dotnet build ValleyDuo.Mod.csproj -c Release -o out

Copy `out/ValleyDuo.dll` and `manifest.json` to `Mods/ValleyDuo`.
