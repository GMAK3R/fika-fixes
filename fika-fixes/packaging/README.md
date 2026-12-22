# FikaFixes — release packaging

`build-release.py` builds both halves of the bundle and produces the release zip (the one users
drop onto their install). It is the single entry point for a rebuild:

```
python fika-fixes/packaging/build-release.py                       -> fika-fixes-<version>.zip in the workspace root
python fika-fixes/packaging/build-release.py --out fika-fixes-2.28.0.zip
python fika-fixes/packaging/build-release.py --skip-build          -> repackage the current bin/ outputs only
```

The client build needs an SPT client folder with `BepInEx/core` + `BepInEx/interop`; by default the
script uses `<workspace>/spt5` (override with `--spt-client-path`).

## What goes into the zip, and where it comes from

| Path in the zip | Source |
| --- | --- |
| `README.md` | `fika-fixes/README.md` |
| `BepInEx/plugins/FikaFixes/FikaFixes.dll` | client build — `FikaFixes.Client/bin/Release/FikaFixes.dll` |
| `BepInEx/plugins/FikaFixes/README.md` | `FikaFixes.Client/README.md` |
| `BepInEx/plugins/FikaFixes/server_ip.json` | `FikaFixes.Client/server_ip.json` |
| `SPT_Runtime/user/mods/fika-fixes/FikaFixes.dll` | server build — `fika-fixes/bin/Release/FikaFixes/FikaFixes.dll` |
| `SPT_Runtime/user/mods/fika-fixes/config/*.json` | `fika-fixes/config/` |
| `SPT_Runtime/user/mods/fika-fixes/spawns/*.json` | `fika-fixes/spawns/` |
| `SPT_Runtime/user/mods/fika-server/assets/database/locales/global/*.json` | `fika-fixes/fika-server-locales/` |
| `SPT_Runtime/user/sptappdata/files/quest/icon/*.jpg` | `fika-fixes/packaging/quest-icons/` |

Everything a release carries therefore lives in the workspace — nothing is pulled from a live
install or an old staging folder.

## Bumping a release version

1. `fika-fixes/src/FikaFixesMetadata.cs` — `Version`.
2. `FikaFixes.Client/Plugin.cs` — the `BepInPlugin(..., "x.y.z")` string.
3. Run the packaging script; the zip name follows the metadata version.

(The `Version` properties in the two `.csproj` files are cosmetic — they only feed the assembly
version and have stayed at 2.17.1 for a while.)
