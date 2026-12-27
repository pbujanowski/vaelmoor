# Vaelmoor
> *A Plight of Ash and Ember*

**Vaelmoor** is a dark-fantasy 2D top-down Action RPG built from scratch in **C# / .NET 10** and **MonoGame**, powered by a custom **zero-allocation Entity-Component-System (ECS)** architecture and a deterministic Python pixel-art & audio synthesis pipeline.

---

## Core Pillars & Mechanics

* **Deliberate Tactical Combat:** Directional melee and ranged combat featuring active guard, timed parries, posture/guard-break staggers, backstabs, stamina-driven footwork, and environmental hazards (bear traps, explosive oil barrels).
* **Light vs. Dread Economy:** Darkness actively erodes your sanity (**Dread**), triggering visual and auditory hallucinations at high thresholds. Raising your oil-fueled **Lantern** wards off Dread and exposes enemy weak points - at the cost of burning scarce fuel and giving away your position. An unlit lantern keeps you hidden in shadow.
* **Three Distinct Paths:** Play as the **Vanguard** (shield wall & parries), **Stalker** (unlit-lantern stealth, shadowstep & backstabs), or **Witch Hunter** (crossbows, silvered bolts & snap-shot dodges), with full character customization (gender, name, and 8 appearance presets per class).
* **Cursed Relics & Off-Hand Gear:** Equip high-risk relics that grant powerful blessings paired with severe curses, wield off-hand ritual catalysts with real costs (lantern oil, Dread), and purchase gear upgrades at the Quartermaster.
* **Branching Quests & New Game+:** Choice-driven quests that alter world flags and camp allegiances, a **Bestiary** and Field Journal filled through combat and lore discoveries, multi-slot save management, and **Ashen Pilgrimage (NG+)**.
* **Six Zones & Four Bosses:** A complete campaign across the Ash Swamp, Cursed Woods, Sunken Catacombs, Charred Abbey and Blackmire Bastion, from the Mire Sovereign to the Void Shepherd.
* **Bilingual Localization:** Full **English** and **Polish** support with dynamic player-name interpolation and grammatical gender inflection (`{g:m|f}`).

---

## Technical Architecture

Vaelmoor is engineered without external game-engine bloat, focusing on strict memory discipline and deterministic simulation:

* **Custom Zero-Allocation ECS (`src/Vaelmoor/Core`, `Components`, `Systems`):**
  * Pure-data structs/components with fixed-order deterministic execution (`GameplaySystemPipeline`).
  * Zero heap allocations per frame in steady-state `Update()` and `Draw()` loops (verified by automated GC allocation unit tests).
  * Event-driven cross-system side effects through `EventBus`; all balance values live in `Data/**/*.json`.
* **Pixel-Crisp Virtual Viewport (`1080p` canvas @ `2 px/u`):**
  * Renders on a `1920x1080` virtual canvas at `2 px/u` (1:1 at 1080p, integer 2x at 4K) with aspect-aware `1728x1080` fallback on 16:10 Steam Deck, Y-sorted depth rendering, nearest-neighbour `PointClamp` presentation, and multi-frame `128x128` (`256x256` boss) sprite sheets.
* **Deterministic Art & Audio Pipeline (`tools/art_pipeline/`):**
  * `generate_assets.py` procedurally synthesizes all character sheets, enemies, weapons, tiles, and PCM `.wav` sound effects under a strict 32-color grimdark palette.
  * `ingest_assets.py` normalizes supplied external pixel art into the project palette, binary alpha, anchors and `Data/Assets/manifest.json` (`--all-incoming` bulk mode, static frames only - never synthesizes animation frames from a single image).
* **Headless xUnit Test Suite (`tests/Vaelmoor.Tests/`):**
  * Comprehensive coverage for combat math, AI state machines, quest branching, save slot serialization, UI layout non-overlap, asset integrity, localization and zero-GC hot paths.

---

## Controls

| Action | Keyboard | Gamepad (Xbox / Standard) |
| :--- | :--- | :--- |
| **Move** | `WASD` / `Arrow Keys` | `Left Stick` |
| **Attack** | `J` | `X` |
| **Guard / Parry** | `K` (hold / tap) | `LB` |
| **Dodge / Backstep** | `Space` | `B` |
| **Interact / Confirm** | `E` / `Enter` | `A` |
| **Toggle Lantern (Stealth)** | `F` | `RB` |
| **Class Ability** | `Q` | `LT` |
| **Inventory** | `Tab` / `I` | `Y` |
| **Field Journal & Map** | `M` | `Left Stick Click` |
| **Bestiary** | `B` | `DPad Up` |
| **Control Legend** | `H` | `DPad Down` |
| **Pause** | `Esc` | `Start` |

---

## Getting Started

### Prerequisites
* [.NET 10 SDK](https://microsoft.com)
* *(Optional)* Python 3.10+ (only needed if regenerating sprites/audio via `tools/art_pipeline/generate_assets.py` or ingesting external assets)

### Build & Run
```bash
# Restore and build the solution
dotnet build Vaelmoor.sln

# Run the game
dotnet run --project src/Vaelmoor/Vaelmoor.csproj
```

### Run Automated Tests
```bash
dotnet test Vaelmoor.sln --nologo -v q
```

### Regenerate Art & Audio Assets *(Optional)*
```bash
python3 tools/art_pipeline/generate_assets.py
```

### Ingest External Pixel Art *(Optional)*
Drop PNGs into `src/Vaelmoor/Content/Raw/Incoming/` and run:
```bash
python3 tools/art_pipeline/ingest_assets.py --all-incoming
```

---

## Project Structure

```text
├── src/Vaelmoor/
│   ├── Components/       # Pure-data ECS components
│   ├── Content/Raw/      # Generated / ingested PNG & audio assets
│   ├── Core/             # ECS World, Camera2D, ViewportManager, System Pipeline
│   ├── Data/             # JSON definitions (Items, Relics, Quests, Zones, Localization, Manifest)
│   ├── Models/           # Serialization & save-slot DTOs
│   ├── Services/         # SaveService, InputService, ZoneLoaderService, QuestService, Localization
│   ├── Systems/          # Deterministic ECS gameplay, AI, combat, animation & render systems
│   └── UI/               # HUD, Inventory, Dialogue, Shop, Bestiary, Journal & Menu overlays
├── tests/Vaelmoor.Tests/ # xUnit unit, integration, balance & zero-GC tests
├── tools/art_pipeline/   # Procedural pixel-art & SFX generator + external asset ingestor
└── docs/                 # Design bible, codebase map, playtest notes, balance & task specs
```

---

## License

This project is open-source and available under the [MIT License](LICENSE).
