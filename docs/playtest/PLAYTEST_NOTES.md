# Playtest Notes (Anti-Slop Evidence)

Required by the Anti-Slop Content Gate (`AGENTS.md`) and audits `V6`/`V7`. Keep entries short and honest; one per content batch/system.

## Template
- **Task/PR:**
- **What the player should feel or remember:**
- **Player decision it changes (or lantern/dread link):**
- **Evidence (manual run / test name / telemetry):**
- **Verdict (keep / rework / cut):**

## Entries
<!-- Add newest entries at the top. -->

### T21.1 — Zero-Allocation Biome Weather Particles
- **Task/PR:** T21.1
- **What the player should feel or remember:** Each dark zone has its own air — grey ash drifting in AshSwamp, slanted rain in CursedWoods, rising orange embers in CharredAbbey, pale drifting spores in SunkenCatacombs — so stepping through a portal reads as a change of place before any enemy appears.
- **Player decision it changes (or lantern/dread link):** Weather is low-alpha (1x1 / 1x3 px, no screen-covering sheets) so trap and telegraph readability stays intact; in the darker zones the particles only catch light near the lantern, reinforcing the lantern↔dread axis by making the unlit dark feel emptier.
- **Evidence (manual run / test name / telemetry):** `WeatherKindMapsFromZoneId`, `WeatherUpdateIsDeterministicAndStaysInsideTheViewBox`, `WeatherUpdateAndRectCollectionDoNotAllocate` (0 bytes allocated over 60 frames x 4 biomes).
- **Verdict (keep / rework / cut):** Keep — needs a manual readability pass on AshSwamp (dense ash) and CursedWoods rain to confirm telegraphs/traps are not obscured at 1080p.
