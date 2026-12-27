# AGENTS.md — Vaelmoor

## Token-Saving Navigation Rules
- **Always read `docs/CODEBASE_MAP.md` first** before opening any file larger than 150 lines (`RenderSystem.cs`, `HudRenderer.cs`, `VaelmoorGame.cs`, `ZoneLoaderService.cs`, `generate_assets.py`), then use `read` with `offset` and `limit` for the exact line range.
- **Targeted Testing During Iteration:** Run `dotnet test --filter FullyQualifiedName~<AreaName> --nologo -v q` while iterating; run the full `dotnet test Vaelmoor.sln --nologo -v q` only once at the end of a task.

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

## Anti-Slop Content Gate (Mandatory for Content Tasks)
Every task that adds content (relics, vows, affixes, enemies, quests, lore, dialogue, shrines, set-pieces, cards, skills, hallucinations, etc.) MUST define in its task file and verify in its PR:
1. **One Memorable Twist:** each entry changes a player decision or approach. Pure `±%` stat filler is rejected — at least one twist must be described in the PR/playtest note.
2. **Authored Voice:** each new entry ships at least 2–3 sentences of original prose (lore/flavor/dialogue) in Vaelmoor tone (`docs/VAELMOOR_BIBLE.md`), localized in `en.json` and `pl.json`. One-line placeholder descriptions fail review.
3. **Lantern/Dread Link:** state explicitly how the entry connects to the lantern↔dread axis, or why it deliberately does not.
4. **No Quotas:** prefer fewer handcrafted entries over symmetric filler. Do not add "one per zone/class/enemy" content unless it carries a unique twist.
5. **Playtest Note:** add one short entry to `docs/playtest/PLAYTEST_NOTES.md` (what the player should feel/remember, decision it changes, evidence, keep/rework/cut).
6. **No Frame/Prose Synthesis:** never auto-generate animation frames from a single AI image; never ship placeholder text that only passes tests.

## Token & Cost Optimization
- **Surgical Context:** Read ONLY files listed in the active task's `Context Files` section unless a compile error requires inspecting a referenced type. NEVER read historical `docs/tasks/T*.md` files or scan unrelated folders.
- **250-Line Cap (Global):** NEVER read any file over 250 lines in full (especially `.json` files, `HudRenderer.cs`, `VaelmoorGame.cs`, `RenderSystem.cs`, `generate_assets.py`, or large test files). Always locate symbols with `grep` first and read 80–120 line slices around matches.
- **Quiet CLI Output:** Run `dotnet build -v q` and `dotnet test --nologo -v q` to avoid flooding context with verbose logs.
- **Batch Tool Calls:** Issue parallel file reads/edits in a single turn whenever possible to minimize agent turns.

## Response Style
- **Be terse:** NO conversational filler, intros, outros, or unsolicited explanations.
- **Tool-first:** Edit files directly using tools; NEVER paste full file contents in chat.
- **Minimal summary:** After finishing a task, output ONLY a 2-3 bullet list of modified files and `dotnet test` status. Explain code ONLY if explicitly asked.
