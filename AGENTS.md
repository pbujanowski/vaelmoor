# AGENTS.md - Vaelmoor Development Guidelines

## Project Overview
- **Title:** Vaelmoor
- **Genre:** 2D Top-Down Dark Fantasy Action-RPG
- **Tech Stack:** C# (.NET 10.0), MonoGame 3.8.* (DesktopGL), xUnit (Unit Tests)
- **Visual & Audio Pipeline:** AI-generated 2D sprites (`.png` with transparent background, standardized `128x128` grid (world units stay `64x64`; bosses `256x256`, detached `wpn_*`/`shd_*` overlays `64x64`, per T7.1)) and AI/procedural SFX & ambient loops (`.wav` / `.ogg`) loaded from `Content/Raw/` via `manifest.json`, with automatic greybox/silent fallbacks when assets are missing.

## Core Design & Input Pillars
1. **8-Directional Aiming & Movement (No Mouse Aiming):**
   - Movement is 8-directional via Keyboard (WASD/Arrows) or GamePad Left Stick.
   - Combat orientation uses `FacingDirection` (normalized 8-directional vector). Melee attacks hit in a frontal cone (`Vector2.Dot >= 0.5f`); ranged attacks use `FacingDirection` with a narrow `±15°` soft-aim assist.
   - Holding Block locks `FacingDirection` (strafing).
2. **Rigid Classes with Distinct Defense:**
   - Classes (`Vanguard`, `Stalker`, `WitchHunter`) have fixed weapon affinities and unique defensive mechanics (`ParryBlock`, `Shadowstep`, `SnapShotDodge`).
   - Character customization (appearance/names) is deferred until core gameplay loops are complete.
3. **Lantern & Dread Risk-Reward:**
   - Lighting the off-hand Lantern exposes monster weaknesses (`+25%` damage) and reduces `CurrentDread`, but doubles player visibility (`2.0x`) to enemies.

## Coordinate Convention (Center-Origin)
- `TransformComponent.Position` is the exact geometric **center** of every entity: player, enemies, obstacles, walls, projectiles.
- `ColliderComponent.Bounds` holds the size; the AABB is `[Position.X + Offset.X - HalfWidth, Position.Y + Offset.Y - HalfHeight]` to `[Position.X + Offset.X + HalfWidth, Position.Y + Offset.Y + HalfHeight]`. `Offset` shifts the box center and is `Vector2.Zero` for a centered body.
- `RenderSystem` and `DebugRenderSystem` draw every sprite, greybox rectangle and wireframe collider centered on the position (`Position - Size * 0.5f`), so visual edges match physical AABB edges pixel-for-pixel.
- No system may assume a bottom-center or top-left anchor.

## Strict Architecture & Coding Rules
1. **Zero-Allocation Hot Paths:**
   - NEVER use LINQ, boxing (`object`), `foreach` over non-struct enumerators, or heap allocations inside `Update()` or `Draw()`.
   - Iterate ECS components strictly via `ComponentPool<T>` Sparse-Set dense arrays (`ReadOnlySpan<int>`).
   - Components MUST be pure data structs/classes without gameplay logic.
2. **Deterministic System Execution:**
   - All gameplay logic lives in `ISystem` implementations registered in `World` in a strict, deterministic order:
     `Input -> AI -> Boss -> Stealth -> Hallucination -> ActionState -> Movement -> Collision -> WorldProp -> Combat -> Defense -> Projectiles -> Loot -> Progression -> Interaction -> ZoneTransition -> Animation -> Cleanup`.
3. **Combat Phase Discipline:**
   - All melee and ranged attacks (player and enemy) MUST progress through `ActionPhase.Windup` -> `ActionPhase.Active` -> `ActionPhase.Recovery`.
   - Damage is evaluated strictly once per swing during `ActionPhase.Active` (guarded by `HasHitThisSwing`).
4. **Decoupled Event-Driven Side Effects:**
   - Cross-system side effects (XP gain, quest progress, loot drops, floating combat text, SFX triggers) MUST use `EventBus` events, never direct system-to-system calls.
5. **Graceful Asset Fallback:**
   - `AssetManager`, `RenderSystem`, and `AudioService` MUST NEVER crash if a `.png`, `.wav`, or `.ogg` file is missing; always fall back to color-coded greybox primitives or no-op audio with a single startup warning.
6. **Data-Driven Design & Localization:**
   - Classes, enemies, drop tables, items, skills, quests, zones, and strings live in `Data/**/*.json`. Never hardcode game balance values or UI text in C#.
   - All player-facing strings use `LocalizationService.Get(key)`.
7. **Single Task Scope & Verification:**
   - Implement ONLY the active task (`T#.#`) defined in `TASKS.md`. Do not scaffold future tasks prematurely.
   - Every task must compile cleanly (`dotnet build`) and include unit tests in `Vaelmoor.Tests` (`dotnet test`) covering core logic and edge cases.

## Repository Structure
- `src/Vaelmoor/` — Main MonoGame project (`Core/`, `Components/`, `Systems/`, `Services/`, `Models/`, `UI/`, `Data/`, `Content/Raw/`)
- `tests/Vaelmoor.Tests/` — xUnit test project
- `docs/tasks/` — Atomic task specifications (`T1.1.md` – `T5.4.md`)
- `TASKS.md` — Master progress tracker
