# AGENTS.md — Vaelmoor

## Stack & Structure
- **Stack:** C# (.NET 10.0), MonoGame 3.8.* (DesktopGL), xUnit.
- **Paths:** `src/Vaelmoor/` (`Core/`, `Components/`, `Systems/`, `Services/`, `Models/`, `UI/`, `Data/`, `Content/Raw/`), `tests/Vaelmoor.Tests/`, `docs/tasks/`, `TASKS.md`.
- **Assets:** `Content/Raw/` via `manifest.json`. Sprites: `128x128` PNG (world `64x64`, bosses `256x256`, `wpn_*`/`shd_*` overlays `64x64`). Audio: `.wav`/`.ogg`. Missing assets MUST fallback to colored greyboxes / silent no-ops with 1 startup warning (never crash).

## Architecture & ECS Rules
1. **Center-Origin Coordinates:** `TransformComponent.Position` is the exact geometric center of all entities. `ColliderComponent.Bounds` AABB: `Position + Offset ± HalfSize`. `RenderSystem` & `DebugRenderSystem` draw centered (`Position - Size * 0.5f`). Never assume top-left or bottom-center anchors.
2. **Zero-Allocation Hot Paths:** NO LINQ, boxing (`object`), non-struct `foreach`, or heap allocations in `Update()`/`Draw()`. Iterate ECS via `ComponentPool<T>` Sparse-Set `ReadOnlySpan<int>`. Components = pure data only (no logic).
3. **Deterministic System Order:** `Input -> AI -> Boss -> Stealth -> Hallucination -> ActionState -> Movement -> Collision -> WorldProp -> Combat -> Defense -> Projectiles -> Loot -> Progression -> RunTelemetry -> Campfire -> Interaction -> ZoneTransition -> PlayerDeath -> Animation -> FloatingText -> Cleanup` (registered by `GameplaySystemPipeline.Register`).
4. **Decoupling & Data:** Cross-system side effects (XP, loot, quests, SFX, floating text) MUST use `EventBus` (no direct system calls). All balance values live in `Data/**/*.json`; all UI text uses `LocalizationService.Get(key)`.

## Domain Conventions
- **Controls & Combat:** 8-directional movement (WASD/Arrows/Left Stick) via normalized `FacingDirection` (no mouse aim). Block locks `FacingDirection`. Melee cone: `Vector2.Dot >= 0.5f`; Ranged: `±15°` soft-aim. Attacks follow `ActionPhase.Windup -> Active -> Recovery`; apply damage once per swing in `Active` (`HasHitThisSwing`).
- **Classes:** `Vanguard` (`ParryBlock`), `Stalker` (`Shadowstep`), `WitchHunter` (`SnapShotDodge`).

## Workflow & Verification
- Implement ONLY the active task (`T#.#`) from `TASKS.md`—no premature scaffolding.
- Every task MUST pass `dotnet build` and `dotnet test` (covering core logic & edge cases in `Vaelmoor.Tests`).

## Response Style
- **Be terse:** NO conversational filler, intros, outros, or unsolicited explanations.
- **Tool-first:** Edit files directly using tools; NEVER paste full file contents in chat.
- **Minimal summary:** After finishing a task, output ONLY a 2-3 bullet list of modified files and `dotnet test` status. Explain code ONLY if explicitly asked.
