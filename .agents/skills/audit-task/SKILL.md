---
name: audit-task
description: Audits the current feature branch against AGENTS.md and the active task spec before PR/merge.
---

Target task: `$ARGUMENTS` (if empty, derive from current git branch `feat/t#.#`).

1. Read `AGENTS.md`, `TASKS.md`, and `docs/tasks/<task>.md`, plus run `git status -s` and `git diff main --stat` in parallel.
2. Inspect `git diff main` (in targeted slices if large) and audit against `AGENTS.md` (Zero-Allocation `Update`/`Draw`, pure-data components, `EventBus` decoupling, no Mouse input, localized strings) and `[x]` in `TASKS.md`.
3. Fix any violations or missing edge-case tests in `tests/Vaelmoor.Tests`.
4. Verify with quiet output: `dotnet build Vaelmoor.sln -c Release -v q && dotnet test Vaelmoor.sln -c Release --nologo -v q`.
5. Output ONLY a terse pass/fail report (max 5 lines) and a `fix(scope): ...` commit block if fixes were applied.
