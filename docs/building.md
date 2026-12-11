# Build and verify Sounding

Use the .NET 10 SDK selected by [`global.json`](../global.json). The plugin targets .NET Standard 2.1 for the Sea Power player, and the offline fixture targets .NET 10. Open `Sounding.slnx` in Rider to work on both projects.

## Find the installed references

Open **Manage → Browse local files** for Sea Power in Steam. Use that directory as `GameDir`. A build reads these files from the installation with BepInEx set up.

| Under `GameDir` | Files |
|---|---|
| `Sea Power_Data/Managed/` | `Seapower-Scripts.dll`, `UnityEngine.dll`, and `UnityEngine.CoreModule.dll` |
| `BepInEx/core/` | `BepInEx.dll` and `0Harmony.dll` |

Pass `GameDir` on the command line, or create the ignored `Directory.Build.local.props` at the repository root to set it for Rider and the CLI. Use an absolute path for the chosen library.

```xml
<Project>
  <PropertyGroup>
    <GameDir>D:/SteamLibrary/steamapps/common/Sea Power</GameDir>
  </PropertyGroup>
</Project>
```

## Build, stage, and test

Run from the repository root. Replace the example Steam path with your installation. With the local props file in place, omit the `-p:GameDir` arguments.

```powershell
$gameDir = 'C:/Program Files (x86)/Steam/steamapps/common/Sea Power'
dotnet build Sounding.slnx -c Release "-p:GameDir=$gameDir"
dotnet build src/Sounding/Sounding.csproj -c Release -t:PackageWorkshop "-p:GameDir=$gameDir"
dotnet run --project tests/Sounding.Tests -c Release --no-build -- dist/Sounding
```

`PackageWorkshop` stages `Sounding.dll`, `_info.ini`, and `LICENSE.txt` in `dist/Sounding/`. It stops if it finds another file in the staging directory. Move any unexpected files out before retrying. Sea Power, Unity, BepInEx, and HarmonyX provide the compile references in place. The Steam **Add/Remove Required Items** setting for Keel is a release step. [Task 4.4b](https://github.com/SEARATS/Sounding/issues/68) · [Keel’s Workshop packaging guide](https://github.com/SEARATS/RatsSeaPowerKeel/blob/a4524ba26a5993dd32c9a814ad5e65463a03afd6/docs/for-mod-authors.md)

To verify an existing staged folder on a machine with only the SDK, build and run the test project directly. It reads the package and DLL metadata without loading Unity, BepInEx, or the game.

```powershell
dotnet run --project tests/Sounding.Tests -c Release -- '<path-to-staged-Sounding-folder>'
```

Expect three `PASS` lines and the SHA-256 of `Sounding.dll`. Record the source revision and hash in the build report. The offline fixture verifies the scaffold for [task 1.1a](https://github.com/SEARATS/Sounding/issues/4). Startup integration and same-binary retail loading have separate acceptance checks in [task 1.1b](https://github.com/SEARATS/Sounding/issues/5) and [task 1.1c](https://github.com/SEARATS/Sounding/issues/6).
