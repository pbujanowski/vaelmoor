# Phase 11 Vertical Slice Playtest Checklist (T11.7)

Goal: a repeatable 30–45 minute human session that covers the full vertical slice and records the telemetry values shown on the victory summary and on the debug overlay key metrics.

## Setup

- Fresh save slot, default settings, keyboard/mouse or gamepad (note which one).
- One observer keeps a timer and writes answers in the table at the end.
- Target length: 30–45 minutes from New Game to the victory summary.

## Script

1. **New game (0:00–3:00)**
   - Pick a class and character appearance/name.
   - Do not explain controls before the first minute. Note when the player understood move, attack, guard/parry, footwork/backstep, lantern and interact from the HUD legend and hints alone.
2. **Camp (3:00–7:00)**
   - Talk to Warden and accept `HuntTheDireWolves`.
   - Find the Quartermaster and MossWitch, accept `GatherGraveMoss`.
   - Rest at the campfire once, check the save/continue feedback, buy one consumable if gold allows.
3. **CursedWoods (7:00–18:00)**
   - Use the portal to CursedWoods.
   - Complete `HuntTheDireWolves` (3 Beast kills) and gather 2 GraveMoss.
   - Fight at least one PackFlanker, one Duelist and one Charger.
   - Light and extinguish the lantern; check fuel drain and Dread change.
   - Return to camp, turn in `HuntTheDireWolves`, open `AshSwamp` through `GatherGraveMoss`.
4. **AshSwamp and boss (18:00–33:00)**
   - Enter AshSwamp, fight at least one MireGhoul and one SwampLurker.
   - Find the boss arena and fight The Mire Sovereign. Note how many deaths and retries happened.
   - Learn the windup telegraph and the weak-point window; use the lantern.
   - Pick up the SwampHeart. Return to camp and accept `HeartOfTheMire`.
5. **HeartOfTheMire branch and summary (33:00–45:00)**
   - Choose one branch (Purify or Consume) and confirm it.
   - Read the victory summary: enemies slain, parries, time, deaths, damage taken, time per zone, quest branches, world flags.
   - Optional: start Ashen Pilgrimage (NG+) and verify the run counters reset, then return to menu.

## Observation Questions

- Did the player understand every core control without reading external docs? Which control needed a hint?
- Was any objective unclear or did the player lose the way? Where?
- Did any softlock or stuck state happen (portal, boss arena, dialogue, shop, death/respawn, save)?
- Could the player read enemy telegraphs? How many attempts until the boss windup was recognized?
- Did each death feel caused by a readable mistake, not by an unseen hit or unclear state?
- Was the session length inside 30–45 minutes? Where did it drag or rush?
- Did the lantern/Dread trade-off matter, or was one option clearly always better?
- Were the victory numbers consistent with what happened in the run?

## Pass/Fail Thresholds

| Area | Pass | Fail |
| --- | --- | --- |
| Controls | All core actions used within the first 5 minutes without external docs | Player asks how to move, attack, guard, dodge or interact |
| Softlocks | Zero softlocks or stuck states | Any unrecoverable or reload-only state |
| Objectives | Player always knows the next objective from HUD/journal/NPC text | Player wanders with no objective for more than 2 minutes |
| Boss telegraphs | Boss windup learned within 3 attempts | Player reports hits with no readable warning after 5 attempts |
| Death fairness | Every death is explained by a seen windup, Dread, or resource mistake | Two or more deaths reported as unfair or invisible |
| Session length | 30–45 minutes from New Game to summary | Under 25 or over 55 minutes |
| Balance | Direct route reaches the boss around level 2–4, completionist 6–9; boss fight lasts roughly 10–40s of active hits | Boss one-shot or trivial, or unbeatable with the available gear |
| Economy | Player can afford at least the first weapon upgrade and meaningful consumables | Player cannot buy anything across the whole run |
| Summary/NG+ | Victory summary shows all lines; NG+ resets the run counters | Missing lines, wrong values, or counters carried into the new run |

## Recorded Run

| Field | Value |
| --- | --- |
| Date / build / class / input | |
| Total session time | |
| Enemies slain / parries | |
| Deaths / boss attempts | |
| Damage taken | |
| Time per zone (from summary or telemetry) | |
| Quest branches / world flags | |
| Gold earned / spent, item uses, lantern fuel consumed, highest Dread | |
| Softlocks or bugs | |
| Pass/Fail per threshold row | |

Record extended telemetry with the fixed automated scenario in `tests/Vaelmoor.Tests/Balance/BalanceBaselineTests.cs` (`FixedTelemetryScenarioRecordsReferenceValues`) and compare it with `docs/balance/PHASE11_BASELINE.md`.
