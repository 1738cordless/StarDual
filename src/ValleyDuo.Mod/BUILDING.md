# Building Stardual

Needs the .NET 10 SDK. Put these reference DLLs in a `refs` folder next to the `Stardual` source folder (they aren't
included, as they belong to others):

- from your Cinderbox app: `Mono.Android`, `Mono.Android.Runtime`, `Java.Interop`, `MonoGame.Framework`
- from your game: `Stardew Valley`, `StardewValley.GameData`, `xTile`
- from SMAPI: `StardewModdingAPI`, `SMAPI.Toolkit.CoreInterfaces`, `0Harmony`

Then:

    dotnet build Stardual.csproj -c Release -o out

Copy `out/Stardual.dll` and `manifest.json` to `Mods/Stardual`.

`Test/` is a desktop build that runs a script and saves the second screen as pictures. It is for development only.
