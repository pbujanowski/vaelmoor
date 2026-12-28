# Legacy Slop Audit (T23.5)

Scope: shipped early/mid-game content and presentation — zones, quests, world flags, one-off mechanics,
character/boss/prop art groups, and audio layers. Verdicts are `keep / rework / cut` with a one-line reason and the
follow-up task that owns the change. System mergers/removals stay in `T23.6`; this audit only rules on them.

Method note: this repository environment has no interactive display session, so verdicts come from the shipped
data files, system code, localization catalogues and the phase 12/13 contact sheets, not a live 30–60 minute human
playthrough. The verdicts below are the audit's rulings for `T23.6`; a manual pass through camp -> CursedWoods ->
AshSwamp -> SunkenCatacombs -> CharredAbbey -> BlackmireBastion is still recommended to confirm feel.

## 1. Zones (6)

| Zone | Identity | Adversarial read | Verdict | Follow-up |
| --- | --- | --- | --- | --- |
| VaelmoorCamp | Distinct hub: 5 NPCs, shop, campfire, brazier, lore tablet, 3 portals | Samey with TrialArena only through shared tiles (intended) | Keep | — |
| CursedWoods | Forest/bandit-wolf read, unique ground/wall art, watchfire, ecology shift | Strongest identity (Beast/Human flip + flag variants); hold as the reference zone | Keep | — |
| AshSwamp | Mire/monster read, boss arena, Drowned Chorus set-piece, no campfire | Shares `zone_swamp_ground`/`wall_swamp`/`ambient_swamp` with the three later zones — identity rests on map layout and set-piece, not visuals/audio | Rework | T24.2 (audio), later art task for unique tiles |
| SunkenCatacombs | Subterranean ruins, Crypt Warden, Sealed Ossuary | Reads as "AshSwamp with pillars" because tiles and ambience are borrowed (only `isSubterranean` differs) | Rework | T23.6 (deep-darkness), T24.2 |
| CharredAbbey | Inquisitor/burning abbey, low ambient darkness 0.25 | Distinct pacing (lit zone) but same borrowed swamp tiles and ambience | Rework | T24.2, later art task |
| BlackmireBastion | Endgame bastion, Void Shepherd, Guttering Vanguard gatehouse | Hardest darkness 0.85 gives it a real identity; still borrowed swamp tiles/ambience | Rework | T24.2, later art task |

Memorable moments: Drowned Chorus (AshSwamp) and the Blackmire gatehouse are the two moments that change approach;
the other zones rely on the boss windup only.

## 2. Quests and world flags

| Quest / flag | Purpose clear | Reactivity visible | Verdict | Follow-up |
| --- | --- | --- | --- | --- |
| HuntTheDireWolves | Yes (kill 3 Beast) | Standard turn-in | Keep | — |
| GatherGraveMoss | Yes, opens AshSwamp | Standard | Keep | — |
| BreakTheBandits | Yes; spare Lieutenant -> BanditLedger; branch choice | Yes: `quartermaster_loyal` / `warden_trusted` change camp dialogue, shop stock and CursedWoods props | Keep | — |
| CutOffTheCult | Yes (kill 3 CultistAcolyte), chained after BreakTheBandits | Low — only XP/oil reward, no flag | Rework | T23.6/future: give it a small flag or fold reward into branch |
| PurgeTheAshSwamp | Title says "Purge" but objective is kill 5 Monster; offered by Warden after wolves | Boss gate is the real payoff | Rework (title/description wording only if prose pass reopens) | T23.4 follow-up |
| HeartOfTheMire | Clear; Purify vs Consume branches | Strong: flags change MossWitch/CampHealer dialogue and shop prices | Keep | — |
| ExtinguishTheVoid | Clear (kill Void Shepherd), ending branches | Flag `ending_rekindle` / `ending_embrace_ash`; journal shows it | Keep | — |
| `heart_purified` / `heart_consumed` | Clear | Visible in camp NPCs + shop | Keep | — |
| `ending_rekindle` / `ending_embrace_ash` | Clear | Visible in journal; no post-ending dialogue | Rework | future content task |
| `quartermaster_loyal` / `warden_trusted` | Clear | Visible in camp + CursedWoods variants | Keep | — |

## 3. One-off mechanics — rulings for the T23.6 consolidation list

| Mechanic | Player understands it? | Pays off more than once? | Verdict | Follow-up |
| --- | --- | --- | --- | --- |
| Reverse lantern | Not present as a separate shipped mechanic (no code/localization entry; only standard lantern toggle exists) | — | Cut (nothing to remove) | Confirm in T23.6 grep; no action if absent |
| Catalysts (CinderCenser / VoidIdol / BloodChalice) | Third resource type (Health via BloodChalice) is a confusing one-off; each catalyst is a separate `CatalystResource` axis | Only CinderCenser (oil) and VoidIdol (Dread) sit on existing axes; BloodChalice is a parallel health-spend rule | Rework | T23.6 item 1: keep oil + Dread only, migrate BloodChalice |
| Hex totems (`DreadTotemComponent`, spawned by Caster enemies in `AISystem`) | Weak readability; reads as an unexplained Dread aura rather than an interruptible incantation | Spawned repeatedly, but no player counter-play is taught | Rework (fold into Caster guard-break telegraph) or Cut if folding is costlier | T23.6 item 2 |
| Oil barrels | Clear: fire projectile / oil interaction detonates them | Reusable across any zone map with orange spawn pixels | Keep (canonical ignition path) | T23.6 item 6 |
| Bear traps | Clear, light-revealed hazard | Reusable; steers route choice | Keep | — |
| Deep-darkness (`isSubterranean`) | Separate visibility penalty stacked on lantern/darkness | Only one zone, easy to miss why it is darker | Rework into zone darkness/dread multiplier | T23.6 item 3 |
| Noise (`StealthComponent` noise level fed to hearing range) | Not surfaced in UI; accidental stealth failures feel unfair | Constant hidden rule | Rework: derive from lantern state + vision cone only | T23.6 item 5 |
| Hunting tiers (bestiary 3-tier knowledge, T8.4) | Tier UI exists but the tier-reward layer duplicates the T22.4 zone-boon reward track | Tier-3 already feeds zone boons; separate tier rewards are redundant | Cut separate tier-reward layer; keep T22.4 track | T23.6 item 4 |
| Ignition sources | Two paths (FireOilFlask + oil barrel interaction vs catalyst-based ignition) | Duplicated burn code | Rework to one canonical path | T23.6 item 6 |

## 4. Art contact-sheet groups

| Group | Read | Verdict | Follow-up |
| --- | --- | --- | --- |
| Vanguard male/female presets (16) | Armoured shield-bearer silhouette holds; 8 presets differ in helmet/shield/trim, genders read at 64px | Keep | — |
| Stalker male/female presets (16) | Hooded compact fighter holds; presets 1/2 and 5/6 are the closest pairs (hood shape + cloak tone) but still distinct in silhouette | Keep (rework weakest pair if a later art task reopens) | — |
| WitchHunter male/female presets (16) | Hat/coat/crossbow reads clearly; strongest preset spread of the three classes | Keep | — |
| Bosses (Mire Sovereign, Crypt Warden, Ashen Inquisitor, Void Shepherd) | Distinct silhouettes and palettes per boss; no palette-swap look | Keep | — |
| World props (bear trap, oil barrel, one-way gate, lore tablet, corpse clue, lore altar, campfire, portal, loot drop, NPC marker) | One shared language with a single bright focal each; legible at ambient darkness | Keep | — |
| Zone tiles | Camp/Woods distinct; AshSwamp, SunkenCatacombs, CharredAbbey and BlackmireBastion share swamp ground/wall tiles | Rework | later art task (not T23.5 — no regeneration here) |

No shipped asset needed a T23.5 change: silhouette/readability is acceptable on the contact sheets and integrity tests
must stay untouched, so art curation makes no edits beyond this ruling.

## 5. Audio layers (for T24.2)

| Layer | Read | Verdict | Follow-up |
| --- | --- | --- | --- |
| Ambient beds (`ambient_camp`, `ambient_woods`, `ambient_swamp`) | Only 3 beds for 4 dark zones; swamp bed is reused by AshSwamp/SunkenCatacombs/CharredAbbey/BlackmireBastion | Rework: give Catacombs, Abbey and Bastion their own identity | T24.2 |
| Footsteps (`sfx_step_camp/woods/swamp`) | Three sets; Catacombs/Abbey/Bastion reuse swamp steps | Rework | T24.2 |
| Combat cues (hit light/heavy, parry, block, guard_break, swing, bow, backstab, backstep, dodge) | Functional, distinct; no generic-sounding offender | Keep | — |
| Telegraph cues (`sfx_enemy_attack_windup`, `sfx_telegraph_glint`, `sfx_guard_break`) | Clear and separate from hits | Keep | — |
| Dread/whisper layer (`sfx_dread_pulse`, `sfx_dread_rattled`, `sfx_dread_terrified`, `sfx_phantom_*`) | Strong identity, tied to the lantern/dread axis | Keep | — |
| UI/feedback (item_pickup, lore_discover, lantern_toggle, portal_enter) | Fine | Keep | — |

## 6. Text/content prune done in T23.5

Removed 35 dead localization keys from `en.json` and `pl.json` (parity kept):
- `input.*` (8) — replaced by `controls.*`; no code path reads them.
- `skill.swordMastery/stealth/archery/crossbowExpert.*` (8) — retired archetype skills, not in `skills.json`.
- `menu.play`, `menu.back`, `menu.options`, `menu.saves.load/delete/slotSummary` (6) — old main-menu keys replaced by
  `menu.continue/newPilgrimage/settings/quit` and `menu.saves.title/empty/confirmDelete`.
- `menu.creator.appearance.1..8` (8) — pre-class/gender key format; the live keys are class+gender prefixed.
- `shop.tab.trade`, `journal.lore.none`, `hud.bestiary.backstab/dread/guardBreak` (5) — unused labels.
Also dropped the dead `hud.bestiary.guardBreak` entry from the `HudRendererTests` wrap list.

Dynamic key families kept intentionally: `lore.*` (resolved via `LoreKey + ".title/.body"`), `world.flag.*`,
`zone.*`, `menu.creator.appearance.<class>.<gender>.<n>`.

## 7. T23.6 consolidation list confirmed

1. Catalysts -> 2 cost types (oil, Dread), retire BloodChalice.
2. Hex totems -> fold into Caster guard-break telegraph or remove.
3. Deep-darkness -> zone multiplier in existing darkness/dread formula.
4. Hunting tiers -> keep only T22.4 bestiary track.
5. Stealth noise -> derive from lantern/light + vision cone only.
6. Ignition -> single path (FireOilFlask + oil barrel).
All six are confirmed as redundant or confusing as shipped; none is a core pillar.
