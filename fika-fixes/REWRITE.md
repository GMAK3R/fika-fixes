# FikaFixes — the rewrite: two PvE profiles, one with seasonal modifiers

Goal
----
The seasonal character should be a SECOND PROFILE THAT BEHAVES EXACTLY LIKE A PVE ONE, reachable
through the seasonal slot, with the season's modifiers applied. No remaining "seasonal handling"
anywhere for the client to notice.

What cannot change (structural)
-------------------------------
SPT gives an account one character, and the client asks for it by account id. The mod's seasonal
slot is the only doorway to a second save, so the slot, the redirected save and the selection
plumbing stay.

Keep
----
- the seasonal slot, its save, the selection/route plumbing
- the MODIFIER / perk / season-effect systems  (checked after every strip below - non negotiable)
- the password system, its configs, the web app, the card locks

Replace with PvE behaviour (strip, one group per build)
------------------------------------------------------
1. traders      EnsureBeginnerTradersUnlocked            (hand-unlocked Therapist/Ragman)
2. quests       FikaFixesSeasonalQuests                  (the mod's own quest definitions)
3. tutorial     the re-offer + the escape-quest guard    (vanilla flow only)
4. identity     the id conventions                       (already PvE-like in 2.14.6)

Method
------
One group out per build, verify after each: traders visible -> starter tasks appear after speaking
to a trader -> tutorial completes like PvE -> identity. Modifier effects checked EVERY time.
If a strip regresses, restore that group only: the backups make it one copy.

Baseline recovery (do this first)
---------------------------------
The 2.14.6 sources were decompiled to scratchpads/zr/rebuilt-2146 (57 files, complete). Copy them
into fika-fixes/src and make it COMPILE before changing anything. Decompiler artifacts to fix, one
file at a time with a build after each - never in a mass edit:
  - ambiguous names: Path / Info / Customization / Range / Version (SPT models vs BCL)
  - explicit calls to implicit operators: X.op_Implicit(y)  ->  y.ToString()
  - the odd genuine semantic difference
A working baseline compiles clean before any strip.

Hard-won constraints (do not relearn these)
-------------------------------------------
- NO mass scripted edits; they fail repeatedly. Small, verified edits only.
- Client-side: never read properties of interop objects - a getter faulted the process
  (MongoID.get__stringID). Fields only, and only where reachable; mostly they are not.
- Config files: the old parser does not strip // comments - a comment naming a key breaks the read.
- The trade change event must be stamped with the CHARACTER being played, not the account id.
- The seasonal save is keyed by the account id; the character inside carries its own id.
- Never pin the mod's own behaviour to a machine or a launch: ids belong in configs.

Backups
-------
scratchpads/zr/fika-fixes-backups/  - every shipped build + the 2.14.6/2.14.2 DLLs
fika-fixes/src-damaged/             - the pre-rewrite tree (moved out of the compile path)
