# Fika Fixes — client plugin (5.0.0)

The client half of Fika Fixes. It only covers the character-selection / PvE flow the server half
needs — nothing else is patched.

## What it does

* **Character password prompt** — asks for the selected character's password on the
  character-selection screen (once per game session), reports whether the server accepted it, and
  disables the game's UI EventSystem while the prompt is open, so nothing behind it can be clicked.
* **Character cards** — every card is given its own mode's character and a pick is corrected on its
  way out if it carries the wrong one (the server drops the stock 'regular' PvP slot).
* **Local PvE matching** — every raid is started through the game's own local/offline matching
  path, so Fika's "Host a raid" flow and the Tour work offline.
* **Tour guards** — the two missing-profile guards the tutorial's setup needs.
* **Story step after raid** — completes the Tour's first step as the results screen appears.

## Config (F12)

| Setting | Default | Meaning |
|---|---|---|
| Enable Fika Fixes | on | master switch |
| Log Every Single Check | off | verbose diagnostics |
| Force Local PvE Matching | on | start raids through local matching |
| Pick Profile By Id | on | per-card character + corrected pick |
| Character Password Prompt | on | show the password prompt |
| Story Step After Raid | on | complete the Tour's first step |

## Build

```
dotnet build -c Release -p:SPTClientPath="C:\path\to\SPT"
```

The version here must match the server half (`BepInPlugin` + `FikaFixes.Client.csproj`).
