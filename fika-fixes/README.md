# Fika Fixes (5.0.0)

A small server + client mod for SPT 5.0.0 that adds:

1. **Profile passwords** — a per-character password asked for on the character-selection screen.
2. **Config web app admin password** — a login for the `/fika-fixes` config editor.
3. **Second (seasonal) character + perk fixes** — a permanent second PvE character saved in
   `user/profiles/pve-season`, with the season's perks/modifiers applied and the fixes they need.

Everything else from the older Fika Fixes (dogtags, melee, boss waves, cultists, log filters,
menu fixes, …) has been removed.

---

## Install

Copy both halves from the zip into the SPT install:

```
BepInEx/plugins/FikaFixes/FikaFixes.dll                  -> client half
SPT_Runtime/user/mods/fika-fixes/                        -> server half
```

Both halves must come from the same zip (the client and server versions are matched).

---

## 1. Profile passwords

Edit `SPT_Runtime/user/mods/fika-fixes/config/profile_passwords.json`:

```json
{
  "Enabled": true,
  "RequireSetup": true,
  "Profiles": {}
}
```

* `RequireSetup: true` — a PvE character with no password asks the player who picks it to set one
  (it then belongs to that account). Set it to `false` if characters without a password should
  stay open.
* `Profiles` is filled in by the mod with every character found on disk; add `"Password": "..."` to
  the ones that should be locked.
* The PvE profile is the one in `SPT_Runtime/user/profiles`.
* The second (seasonal) character is always open — it is never gated.

The character-selection screen shows the prompt; the game UI behind it does not react to clicks
while it is open. The server is what actually refuses a locked card.

---

## 2. Config web app

Open `https://<server>:6969/fika-fixes` (SPT's own port) for a live config editor.

Credentials live in `SPT_Runtime/user/mods/fika-fixes/config/webadmin.json`:

```json
{
  "username": "admin",
  "password": ""
}
```

* An **empty password** leaves the page open.
* A non-empty password shows the sign-in page first; the session cookie lasts until the server
  restarts.

Saving a config from the page applies it to the running server (no restart).

---

## 3. Second (seasonal) character + perks

* A third card appears on the character-selection screen; it is a normal PvE character whose save
  lives in `SPT_Runtime/user/profiles/pve-season/<account id>.json`. It never wipes.
* The season's personal modifiers (perks) are written onto that character and shown in the
  character screen's Modifiers panel.
* The server routes the raid, scav, hideout, trader and profile requests of that session to the
  seasonal save while the second character is the one being played.

---

## Build

The project is built against the SPT 5.0.0 server DLLs in `SptRuntimePath` and the BepInEx /
IL2CPP references of the game folder:

```bash
python fika-fixes/packaging/build-release.py --out fika-fixes-3.0.0.zip --force
```

* Server: `dotnet build fika-fixes/FikaFixes.csproj -c Release`
  (`SptRuntimePath` defaults to `C:\Users\Grady\Downloads\SPTarkov-5.0.0\SPT_Runtime`).
* Client: `dotnet build FikaFixes.Client/FikaFixes.Client.csproj -c Release -p:SPTClientPath=...`

Bump the version in `fika-fixes/src/FikaFixesMetadata.cs`, `FikaFixes.Client/Plugin.cs` and
`FikaFixes.Client/FikaFixes.Client.csproj` for every release.
