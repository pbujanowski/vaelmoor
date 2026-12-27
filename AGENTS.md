# AGENTS.md — Vaelmoor
Auto-loaded; do NOT re-read this file or `.agents/skills/*`.

## Invariants
- Stack: C# .NET 10, MonoGame 3.8 DesktopGL, xUnit. Paths: `src/Vaelmoor/{Core,Components,Systems,Services,Models,UI,Data,Content/Raw}`, `tests/Vaelmoor.Tests/`, `docs/tasks/T#.#.md`, `TASKS.md`.
- Center origin: `TransformComponent.Position` = center; AABB = `Position + Offset ± HalfSize`; draw centered (`Position - Size*0.5f`). Never assume top-left/bottom-center.
- Hot paths: in `Update()`/`Draw()` no LINQ, boxing, non-struct foreach, heap allocs. Iterate ECS via `ComponentPool<T>` Sparse-Set `ReadOnlySpan<int>`. Components pure data.
- System order (`GameplaySystemPipeline.Register`): Input->AI->Boss->Stealth->Hallucination->ActionState->Movement->Collision->WorldProp->Combat->Defense->Projectiles->Loot->Progression->RunTelemetry->Campfire->Interaction->ZoneTransition->PlayerDeath->Animation->FloatingText->Cleanup.
- Decoupling/data: cross-system side effects (XP, loot, quests, SFX, floating text) via `EventBus` only. Balance in `Data/**/*.json`; UI text via `LocalizationService.Get(key)`.
- Controls/combat: 8-dir normalized `FacingDirection` (no mouse aim); block locks `FacingDirection`; melee cone `Vector2.Dot >= 0.5f`; ranged `±15°` soft-aim; phases `Windup->Active->Recovery`; damage once per swing in `Active` (`HasHitThisSwing`).
- Classes: `Vanguard` (`ParryBlock`), `Stalker` (`Shadowstep`), `WitchHunter` (`SnapShotDodge`).
- Assets: `Content/Raw/` via `manifest.json`; sprites `128x128` PNG (world `64x64`, bosses `256x256`, `wpn_*`/`shd_*` `64x64`); audio `.wav`/`.ogg`; missing -> greybox/silent no-op + 1 startup warning, never crash.
- Scope: ONLY active task from `TASKS.md`, no premature scaffolding; add xUnit tests (core + edge cases); tasks must pass `dotnet build` + `dotnet test`.

## Token Budget (hard)
- Max read slice ~80 lines; never read whole file >150 lines (`HudRenderer`, `VaelmoorGame`, `RenderSystem`, `ZoneLoaderService`, `AnimationSystem`, `AISystem`, `generate_assets.py`, `AssetIntegrityTests`, `manifest.json`, `en.json`/`pl.json`). Locate with `rg -n`, then `read offset/limit` or `sed -n 'A,Bp'`; JSON keys via `rg -n -C2`. `docs/CODEBASE_MAP.md`: grep target section only.
- Read task file once; never re-read files in context or historical `docs/tasks/T*.md`; don't read `TASKS.md` whole.
- Batch independent tool calls; use targeted `edit`, never rewrite large files. Read ONLY task `Context Files` (referenced types only on compile error).
- CLI: `dotnet build Vaelmoor.sln -v q -nologo -clp:ErrorsOnly`; iterate with `dotnet test --filter FullyQualifiedName~<Area> --nologo -v q`; full `dotnet test Vaelmoor.sln --nologo -v q` once at end; pipe noisy output to `| tail -25`; diffs via `--stat` and <=100-line slices.

## Anti-Slop Gate (content tasks: relics, vows, affixes, enemies, quests, lore, dialogue, shrines, set-pieces, cards, skills, hallucinations, etc.)
Define in task file, verify in PR:
1. One memorable twist changing player decision/approach (no pure ±% filler).
2. Authored voice: >=2–3 sentences original Vaelmoor prose (`docs/VAELMOOR_BIBLE.md`), localized in `en.json` + `pl.json`; no one-line placeholders.
3. Lantern/dread link explicit or justified absence.
4. No quotas: fewer handcrafted entries over symmetric filler.
5. Playtest entry in `docs/playtest/PLAYTEST_NOTES.md` (feel, decision changed, evidence, keep/rework/cut).
6. No frame/prose synthesis (never auto-generate frames from one image; no placeholder text just passing tests).

## Response
Terse, no filler/intros/outros; tool-first, never paste full file contents/code unless asked. Final: 2–3 bullets (modified paths, `dotnet test` status) + commit block only if skill asks.
