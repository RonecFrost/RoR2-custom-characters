# Development instructions

- Target the actual installed Risk of Rain 2 build (currently 1.5.1#1252, Unity 2021.3.45f2). Record the BepInEx and R2API versions when diagnosing.
- A successful compile is NOT a successful gameplay test. Publicized/reference assemblies may expose private members that are inaccessible in the installed game.
- Use explicit Unity Component properties rather than shadowed RoR2 cached fields; in particular never use CharacterBody.transform directly. The v0.1.4 log established FieldAccessException in Throw and Step. Inspect actual access modifiers and method bodies before choosing APIs.
- Prefer existing vanilla implementations: Bandit Serrated Shiv projectile; Huntress Blink for movement; Mercenary primary for animation/timing. Use runtime asset references; do not redistribute proprietary assemblies/assets or commit full decompiled game source.
- Obtain actual logs, focused reference snippets, asset names/component dumps, and screenshots from the matching local game build. Keep personal paths, account identifiers and full logs out of public GitHub.
- Keep the mod in a separate test profile. Make small changes, compile, publish unique versioned prereleases, then validate in-game. Clearly label untested changes.
- Acceptance checks: survivor selectable; held primary repeats at normal cadence; kunai travels, hits terrain and enemies, sticks; four anchor cap scales with Backup Magazine; closest aim-direction anchor enlarges and crosshair highlights; directional step works without an anchor; anchor warp consumes selected anchor; special damages each enemy anchor and preserves terrain anchors; host and client tests.
- Reference docs: https://risk-of-thunder.github.io/R2Wiki/Mod-Creation/C%23-Programming/Assembly-References/ and https://risk-of-thunder.github.io/R2Wiki/Mod-Creation/Updating-Your-Mods/Updating-Core-API-Changelog-1.5.1/
