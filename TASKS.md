# Vaelmoor - Master Task List (Complete Roadmap)

## Completed
- [x] Project architecture, naming (`Vaelmoor`), input/aiming rules & `AGENTS.md` definition.
- [x] Architecture, Game Design & AI Asset Pipeline Audit.

## Phase 1: Core Engine, Input & Movement
- [x] **T1.1:** Project Initialization & Folder Structure
- [x] **T1.2:** LocalizationService & InputService (Keyboard, Mouse, GamePad + Crouch & Lantern Toggle)
- [x] **T1.3:** Zero-Allocation Sparse-Set ECS (`EntityManager`, `World` System Scheduler) & `EventBus`
- [x] **T1.4:** Movement Components & 8-Directional `MovementSystem` (with Block-Strafing)
- [x] **T1.5:** Smooth 2D Camera, AABB Wall Collisions & Sprite/Greybox Hybrid Renderer
- [x] **T1.6:** Game State Manager (`ClassSelect`, `Playing`, `Paused`) & Debug Overlay (`F1`)
- [x] **T1.7:** Unify Center-Origin Coordinate Convention & Fix AABB Collision Offset
- [x] **T1.8:** Zero-Allocation Y-Sorting in `RenderSystem`

## Phase 2: Classes, Attributes & Combat Core
- [x] **T2.1:** Rigid Character Classes (JSON) & `StatsComponent` (Attributes, Stamina & Dread/Lantern)
- [x] **T2.2:** Combat Action State Machine (`Windup`, `Active`, `Recovery`) & Input Buffer
- [x] **T2.3:** Directional Melee Combat System (Cone Hitbox, Backstab, Hitstop & Knockback)
- [x] **T2.4:** Class-Specific Defensive Mechanics (Vanguard Parry/Block, Stalker Shadowstep, WitchHunter Snap-Shot Dodge)
- [x] **T2.5:** Ranged Combat System (Bow/Crossbow Projectiles with Soft-Aim Assist & Faction Filtering)

## Phase 3: Enemies, AI, Stealth, Ecology & Loot
- [x] **T3.1:** Enemy Data Schema (JSON: Beasts, Humans, Monsters) & `AIComponent` with Telegraphed Attacks
- [x] **T3.2:** Enemy AI State Machine & Inter-Faction Warfare (`Beasts` vs `Bandits` vs `Monsters`)
- [x] **T3.2b:** Wire Data-Driven Classes & Enemies into `VaelmoorGame`, Fix Enemy Swing Timings & Death Cleanup
- [x] **T3.3:** Image-Based Zone Map Loader (Color-Coded PNG -> Tilemap & Spawns) & Biome Manager
- [x] **T3.4:** Stealth, Awareness & Lantern Darkness System (Vision Cone + Noise + Light/Dread Trade-off)
- [x] **T3.5:** World Loot & Pickup System (`WorldDropComponent`, Drop Tables & `ItemCollectedEvent`)

## Phase 4: Progression, Inventory, Skills & Quests
- [x] **T4.1:** Equipment & Inventory System (Weapons, Armor, Lantern Off-Hand, Consumables)
- [x] **T4.2:** Experience, Leveling & Class Skill Trees (Sword, Stealth, Bow, Crossbow)
- [x] **T4.3:** Event-Driven Quest System & NPC Interaction (`Talk`, `Accept Quest`, `Reward`)
- [x] **T4.4:** Minimal HUD & Inventory Overlay (Health, Stamina, Dread, Lantern, Active Quest)
- [x] **T4.5:** Equipment Combat Integration, Starting Loadouts & Inventory Input Lock

## Phase 5: Core Game Loop, AI Audio-Visuals & Polish
- [x] **T5.1:** AI Sprite & Audio Asset Pipeline (`AssetManifest`, Sprite Animations, `AudioService` & Ambient Loops)
- [x] **T5.2:** Campfire Hub, Player Death & Respawn Loop (Safe Zone, Dread Reset & Death Penalty)
- [x] **T5.3:** Save & Load System (JSON Serialization of Player Stats, Inventory, Equipment & Quests)
- [x] **T5.4:** Combat Juiciness (`FloatingCombatText`, Telegraph Decals) & JSON Data Integrity Validator Tests

## Phase 6: World Layout & Zone Transitions
- [x] **T6.1:** Data-Driven Zone Switching, Portals & Zero-Alloc World Reset
- [x] **T6.2:** Zone Layout Maps & Biome Wall Differentiation
- [x] **T6.3:** AI Visual & Audio Asset Production Pipeline & Art Bible
- [x] **T6.4:** Lantern Fuel Economy, Dread Thresholds & Item Expansion
- [x] **T6.5:** Multi-Zone Questline, New Enemies & Dynamic Darkness Overlay
## Phase 7: HD Visual Overhaul, Gothic Combat & Survival Depth
- [x] **T7.1:** HD Visual & UI Upgrade (`128x128` World/Characters, `256x256` Bosses, `1080p` Camera/UI Scale & Full Asset Regeneration)
- [x] **T7.1b:** Gothic-Style Rhythmic Combat (No Roll, Directional Guards, Enemy Guard AI, Guard Clank & Detached Weapon Layer)
- [x] **T7.2:** Gothic-Style Rhythmic Combat (Enemy Guards, Timed Parries, Grounded `Backstep`, Detached Weapon Layer & Kinematics)
- [x] **T7.3:** Dynamic Input-Aware HUD Control Legend (Auto Keyboard / GamePad Switching & Zero-Allocation Cache)
- [x] **T7.4:** Dread Hallucinations & Psychological Horror System (Phantom Sounds & Light-Dissolving Shadow Stalkers)
- [x] **T7.5:** Quartermaster Shop, Gold Economy & Weapon Forging/Upgrading
- [x] **T7.6:** Mechanical Class Skill Trees (Active & Tactical Combat/Lantern Modifiers)
- [x] **T7.7:** Display Viewport Scaling, Aspect Ratio Support (`16:9` & `16:10` Steam Deck) & Pixel-Perfect Camera

## Phase 8: Interactive World, Branching Consequences, Boss & Final Polish
- [x] **T8.1:** Interactive World Props (Light-Revealed `BearTrap`, Detonating `OilBarrel`, `OneWayGate` Shortcuts)
- [x] **T8.2:** Branching Quest Outcomes & Moral Consequences (`BreakTheBandits` & `HeartOfTheMire` World Flags)
- [x] **T8.3:** Final Boss Encounter — *"The Mire Sovereign"* (`256x256` Multi-Phase Arena & Lantern Weak-Point Exposure)
- [x] **T8.4:** Lore Bestiary (Corpse/Altar Inspection & Hunting Tiers) & Cursed Relics
- [x] **T8.5:** Victory Summary Screen, *Ashen Pilgrimage (NG+)* & End-to-End Headless Campaign Smoke Tests
- [x] **T8.6:** Main Menu Campfire Diorama, Pause Menu & Persistent `SettingsService`

## Phase 9: Verification & QA
- [x] **V1:** Architecture, Zero-Allocation Hot Paths & ECS Hygiene Audit (`ArchitectureAuditTests`)
- [x] **V2:** Data Integrity, Asset Resolution, Localization & Save/Load Audit (`DataIntegrityTests`)
- [x] **V3:** Headless End-to-End Gameplay Audit (`EndToEndAuditTests`) & Wiring Verification

## Phase 10: Polish, Immersion, Audio & Character Identity
- [x] **T10.1:** Token-Optimized AI Workflow & Mouse Input Removal
- [x] **T10.2:** Polish Diacritics (`ą, ć, ę, ł, ń, ó, ś, ź, ż`) & Complete Weapon Localization
- [x] **T10.3:** Audio Playback Fix (Main Menu & Ambient) & Organic Footstep Synthesis
- [x] **T10.4:** Pixel-Perfect Entity & Camera Snapping (Fix Texture Shimmer)
- [x] **T10.5:** 4-Directional Sprites (`Down`, `Up`, `Side`), Visible Equipment & Ground Reticle
- [x] **T10.6:** Discrete Step-by-Step Navigation in Shop & Menus
- [x] **T10.7:** Character Creator (Name, Gender, Appearance) & Diverse NPCs
- [x] **T10.8:** NPC Quest Dialogues, Rumors & Conversational Flow
- [x] **T10.9:** External Asset Ingestion Pipeline & Palette Harmonizer *(superseded and closed by T11.1)*
- [x] **T10.10:** GamePad Haptic Rumble Feedback & Settings Toggle

## Phase 11: Vertical Slice, Onboarding & Game Feel
- [x] **T11.1:** External Asset Ingestion Completion & Repository Hygiene
- [x] **T11.2:** Data-Driven Combat Tuning & Feedback Closure
- [x] **T11.3:** Enemy Role AI & Encounter Identity
- [x] **T11.4:** First-Run Onboarding & Contextual Guidance
- [x] **T11.5:** Field Journal, Zone Map & Objective Wayfinding
- [x] **T11.6:** Campaign Flow, Boss Gating & Victory Integrity
- [x] **T11.7:** Vertical Slice Playtest Telemetry & Balance Baseline

## Phase 12: Character Identity, Silhouette & Customization
- [x] **T12.1:** Gendered Silhouette Overhaul (Player Sprite Pipeline)
- [x] **T12.2:** Expanded Appearance Presets & Character Creator Preview
- [x] **T12.3:** Character Art QA Harness & Silhouette Readability

## Phase 13: Visual Fidelity, Texel Grid & World Art
- [x] **T13.1:** Integer Pixel Scale & Camera Framing (Texel-to-Screen Grid)
- [x] **T13.2:** Unified Asset Texel Density & Resolution Policy
- [x] **T13.3:** World & Environment Art Readability Pass (128px Tier)

## Phase 14: UX, Save Slots, Dialogues & Diegetic Clarity
- [x] **T14.1:** Death Camera Lock & Ground Facing Reticle Removal
- [x] **T14.2:** Dynamic Multi-Slot Save System & Save Browser UI
- [x] **T14.3:** Unified NPC Dialogue Flow & Merchant Quest/Trade Integration
- [x] **T14.4:** World-Space Interaction Prompts & Proximity NPC Nameplates
- [x] **T14.5:** UI Layout Consistency, Text Wrapping & Overlap Guard
- [x] **T14.6:** Equipped Gear Visualization in Inventory & Active Loadout HUD

## Phase 15: Equipment Visuals, Sprite-Sheet Animations & Living World
- [x] **T15.1:** Unique 64x64 Item Sprites, In-Hand Gear & Modular Armor Layer
- [x] **T15.2:** Multi-Frame Player Sprite-Sheet Animations (End of Procedural Sway)
- [x] **T15.3:** Multi-Frame Enemy & Boss Sprite-Sheet Animations
- [x] **T15.4:** NPC Routines & Camp Workstations
- [x] **T15.5:** Environment Richness: Ground Scatter & Tactical Cover Props
- [x] **T15.6:** Mechanics Consolidation — Merge Stealth into Unlit Lantern & Remove Forging
- [x] **V4:** Phase 14–15 UX, Multi-Slot Saves, Dialogue, Sprite-Sheet & Environment Audit (`Phase14_15AuditTests`)

## Phase 16: Game Feel, Hitstop & World Lore
- [x] **T16.1:** Combat Hitstop, Directional Hit-Impulse & Critical Flash
- [x] **T16.2:** World Lore Pickups Placement & Journal Lore Tab
- [x] **T16.3:** Contextual Campfire & Blacksmith Upgrade Feedback

## Phase 17: Dark Magic & Ritual Catalysts
- [x] **T17.1:** Cultist Hex Totems & Interruptible Incantations
- [x] **T17.2:** Off-Hand Ritual Catalysts (Cinder, Void & Blood Magic)
- [x] **T17.3:** Catalyst Sprites, VFX & Localized Descriptions

## Phase 18: World Expansion — Sunken Catacombs
- [x] **T18.1:** Sunken Catacombs Map, Zone Definition & One-Way Camp Shortcut
- [x] **T18.2:** Deep-Darkness Visibility Penalty & Bone Shieldbearer Enemy
- [x] **T18.3:** Crypt Warden Mini-Boss & Dawn-Oil Lantern Upgrade
- [x] **V5:** Phase 16–18 Game Feel, Dark Magic & Sunken Catacombs Audit

## Phase 19: Campaign Finale — Charred Abbey & Blackmire Bastion
- [x] **T19.1:** Charred Abbey Zone, Reverse-Lantern Mechanic & Ashen Inquisitor Mini-Boss
- [x] **T19.2:** Blackmire Bastion Final Fortress & The Void Shepherd Final Boss
- [x] **T19.3:** Campaign Climax Quest, Ending Flags & Victory Screen Finale

## Phase 20: Perchance Art Overhaul & Smart Ingestion Pipeline
- [x] **T20.1:** Static-Only Smart Ingestor (512/1024 -> Palette-Clean Assets; No Frame Synthesis) (`ingest_assets.py`)
- [ ] **T20.2:** Full Incoming Batch Regeneration (All Asset Categories from `Incoming/`, Per-Category Gates & Verdicts)
- [x] **T20.3:** *(merged into T20.2 — do not run separately)*

## Phase 21: Atmosphere, Reactive Audio & Boss Rush
- [ ] **T21.1:** Zero-Allocation Biome Weather Particle System (Ash, Rain, Embers, Spores)
- [ ] **T21.2:** Dread-Reactive Heartbeat & Whisper Audio Layer
- [ ] **T21.3:** Camp Trial of Ash (Boss Rush Arena)
- [ ] **V6:** Phase 19–21 Finale, Perchance Art Overhaul & Atmosphere Audit

## Phase 22: Depth Over Width — Run Modifiers, Builds & Completion Rewards
- [ ] **T22.1:** Run Vows (Risk/Reward Modifiers) & Ascension Tiers (data-only, save-persisted)
- [ ] **T22.2:** Relic Archetype Expansion (4 -> 8 Relics, 4 Authored Additions, reusing `icon_*` sprites)
- [ ] **T22.3:** Skill Branch Choice (One Either/Or Capstone per Class at Tier 5)
- [ ] **T22.4:** Bestiary & Journal Completion Rewards (Per-Zone Boons + Authored Epilogue)

## Phase 23: Reactive World — Ecology, Consequences, Set-Pieces & Editorial Pass
- [ ] **T23.1:** Zone Faction Ecology Shifts (One Authored Shift per Zone + Omen Text & Prop Traces)
- [ ] **T23.2:** World-Flag Reactivity Pass (Camp NPCs, Merchant Stock & One Zone Variant)
- [ ] **T23.3:** Three Handcrafted Zone Set-Pieces (AshSwamp, SunkenCatacombs, BlackmireBastion)
- [ ] **T23.4:** Prose, Lore & Naming Editorial Pass (Bestiary/Items/Quests Voice, ID Audit, Quality Gates) — run first
- [ ] **T23.5:** Legacy Slop Audit (Shipped Content, Art & Audio; `docs/playtest/LEGACY_AUDIT.md`)
- [ ] **T23.6:** Legacy System Consolidation & Prune (Catalysts → 2-cost Off-Hand, Fold Hex Totems/Deep-Darkness/Hunting Tiers/Noise, Single Ignition Path, Save Migration)

## Phase 24: First Ten Minutes, Adaptive Music & Accessibility
- [ ] **T24.1:** First-Run Opening Sequence ("The Waking at Camp", Skippable & Persisted)
- [ ] **T24.2:** Adaptive Music Layers (Explore / Combat / Dread / Boss, Zero-Alloc Crossfade)
- [ ] **T24.3:** Comfort & Accessibility Settings Pass (Shake/Flash Reduction, High-Contrast Telegraphs, UI Text Scale, Assist Preset)

## Phase 25: Demo / Vertical Slice & Release Readiness
- [ ] **T25.1:** Demo / Vertical-Slice Profile & Release Checklist (`docs/RELEASE_CHECKLIST.md`)

## Phase 26: Combat Texture, Run Feedback & Verification
- [ ] **T26.1:** Elite Affixes (3 Handcrafted Afflicted Elites with Distinct Counterplay)
- [ ] **T26.2:** Weapon Archetypes (Per-Weapon Attack Timing, Reach & Arc)
- [ ] **T26.3:** Hallucination Variants (3 Handcrafted False Signals: False Loot, Mimic Shade, Whisper Hint)
- [ ] **T26.4:** Three Wayside Shrines & Merchant Rotation (Authored Bargains, One Offer per Rest)
- [ ] **T26.5:** Run Summary & Personal Records (From `RunTelemetry`, per Class/Slot)
- [ ] **T26.6:** Camp Training Ground (Reward-Suppressed Training Waves at Camp)
- [ ] **T26.7:** Zone Entry Cards & Boss Intro Stingers (Localized, Skippable, No New Art)
- [ ] **T26.8:** Performance & Steam Deck Verification Pass (`docs/PERFORMANCE_NOTES.md`)
- [ ] **V7:** Phase 22–26 Depth, Reactivity, Feel, Combat Texture & Demo Audit
