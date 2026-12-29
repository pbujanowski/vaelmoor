# Phase 11 Vertical Slice Balance Baseline (T11.7)

Measured from the shipped JSON by `tests/Vaelmoor.Tests/Balance/BalanceBaselineTests.cs`.
Re-run and read the numbers with:

```
dotnet test Vaelmoor.sln --filter "FullyQualifiedName~BalanceBaselineTests" --logger "console;verbosity=detailed"
```

## Assumptions

- Player attack cycle is `windup + active + recovery` of the equipped weapon (T26.2): the sword keeps the combat tuning `0.2 + 0.12 + 0.35 = 0.67s`, the dagger overrides it to `0.14 + 0.1 + 0.24 = 0.48s`, the crossbow to `0.26 + 0.14 + 0.38 = 0.78s`, and the great halberd to `0.34 + 0.16 + 0.42 = 0.92s`.
- Melee hit damage uses `combat.json`: `defaultBaseDamage 10 + weapon damage + upgrade bonus + Strength * 0.5 + Dexterity * 0.25`.
- Ranged hit damage uses the equipped weapon damage plus forge bonus (projectile path has no attribute scaling).
- TTK ignores blocks, parries, backstabs, crits, relics, skills, buffs and the boss phase-2 carapace multiplier, so it is a lower bound on real fight length.
- The direct route needs only `GatherGraveMoss` (unlocks `AshSwamp` and the boss) plus the forced objective kills before the boss.
- The completionist route counts every quest and branch reward, every objective kill and a representative set of optional kills (10 DireWolf, 4 DeserterBandit, 3 CursedStag, 3 SwampLurker, 2 CultistAcolyte).

## Measured Baseline

| Metric | Measured | Target range |
| --- | --- | --- |
| Direct-route XP before boss (Vanguard) | 160 XP, level 2 | level 2–4 |
| Completionist XP before boss (Vanguard) | 4460 XP (quests 2420, kills 2040), level 8 | level 6–9, 2500–6000 XP |
| Player hit damage, level 1 Vanguard + RustyBlade | 32 | — |
| DireWolf (PackFlanker) | 2 hits, 1.3s | 2–5 hits, 1–8s |
| DeserterBandit (Duelist) | 3 hits, 2.0s | 2–6 hits, 1–8s |
| BanditArcher (Skirmisher) | 3 hits, 2.0s | 2–5 hits, 1–8s |
| MireGhoul (Bruiser) | 4 hits, 2.7s | 3–8 hits, 1–8s |
| CursedStag (Charger) | 3 hits, 2.0s | 2–6 hits, 1–8s |
| CultistAcolyte (Caster) | 3 hits, 2.0s | 2–5 hits, 1–8s |
| SwampLurker (Ambusher) | 6 hits, 4.0s | 4–10 hits, 1–8s |
| TheMireSovereign (Boss) | 15 hits, 10.1s | 12–30 hits, 8–30s |
| Boss TTK, Vanguard + RustyBlade+1 (32 dmg) | 15 hits, 10.1s | 10–40 hits, 8–40s |
| Boss TTK, Stalker + StalkerDagger+1 (30.75 dmg) | 15 hits, 10.1s | 10–40 hits, 8–40s |
| Boss TTK, WitchHunter + WitchHunterCrossbow+1 (17 dmg) | 27 hits, 18.1s | 10–40 hits, 8–40s |
| Weapon +3 forge gold cost (all classes) | 410 (50 + 120 + 240) | 250–600 |
| Starting gold | 120 (first +1 upgrade affordable at start) | — |
| Guaranteed gold, direct route | 170 (first two steps affordable) | >= 170 |
| Guaranteed gold, completionist route | 423 (full +3 forge affordable) | >= 410 |

Enemy swing cycles (windup + active + recovery) stay in the 0.8–2.6s target band (for example DireWolf 1.15s, MireGhoul 1.85s, SwampLurker 2.5s, Boss 2.05s).

## Fixed Telemetry Scenario

`FixedTelemetryScenarioRecordsReferenceValues` feeds a fixed event sequence with no RNG:
1 camp visit (2:00), 1 CursedWoods visit (10:00+), 1 wolf kill, 1 boss kill, 42 damage to the boss over two hits, 48 damage taken, 1 HealingDraught (+40), 45 lantern fuel burned, 62 max Dread, +60 gold earned, 1 quest accepted, 1 branch quest completed.

Reference output:

- Victory event: `enemies=2, deaths=0, damageTaken=48, branches=1, zones=[VaelmoorCamp 02:00, CursedWoods 10:01]`
- Extended counters: `damageDealt=483, healing=40, itemUses=1, lanternFuel=45, goldEarned=60, maxDread=62, quests=1/1`

No JSON tuning was needed: all values already sit inside their target ranges.

## Comparing After Tuning

1. Change the JSON balance value (`enemies.json`, `classes.json`, `skills.json`, `quests.json`, `items.json`, `upgrades.json`, `combat.json`).
2. Re-run the filtered baseline test and compare the printed numbers with the table above.
3. If a range fails, update the range and this document together with the reason; do not widen a range silently.
4. Compare the fixed telemetry scenario output after event or telemetry changes; the values must match unless the scenario test was changed on purpose.
