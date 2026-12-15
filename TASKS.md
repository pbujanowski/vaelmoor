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
