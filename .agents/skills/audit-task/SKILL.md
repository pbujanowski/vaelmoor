---
name: audit-task
description: Audits the current feature branch against AGENTS.md and the active task specification before merging/PR.
---

1. Read `AGENTS.md` and identify the active task from the current git branch name (e.g., `feat/t1.2` -> `docs/tasks/T1.2.md`). Read that task file and `TASKS.md`.
2. Inspect all changes on the current branch relative to `main` (including staged and unstaged changes via `git status` and `git diff main`).
3. Audit every changed/added `.cs` and `.json` file against:
   - **Zero-Allocation Hot Paths:** Check `Update()` and `Draw()` for any LINQ, boxing (`object`), `foreach` on non-struct enumerators, closures/lambdas, or heap allocations (`new` inside loops).
   - **Architecture & Scope:** Verify components are pure data, systems follow deterministic order, cross-system effects use `EventBus`, and no out-of-scope features were added.
   - **Data & Localization:** Verify no hardcoded gameplay numbers or player-facing strings exist in C#.
   - **Task Completeness:** Check every bullet point in `docs/tasks/T#.#.md` and confirm `TASKS.md` marks the task `[x]`.
4. Fix any violations or missing edge-case unit tests in `tests/Vaelmoor.Core.Tests`.
5. Run `dotnet build Vaelmoor.sln --configuration Release` and `dotnet test Vaelmoor.sln --configuration Release` to mirror CI checks.
6. Output a concise pass/fail audit report and a final Conventional Commit message if any audit fixes were applied.
