---
name: resume-task
description: Resumes an interrupted docs/tasks/ task, preserving partial work with minimal tokens.
---

Target: `$ARGUMENTS`; if empty, derive from branch `feat/t#.#` or grep first `[ ]` in `TASKS.md`.

1. Do NOT re-read `AGENTS.md` (auto-loaded). In one batch: read `docs/tasks/<task>.md`, `git status -s`, `git diff --stat`, `git branch --show-current`.
2. Inspect `git diff` ONLY for already-modified files, in <=100-line slices; skip docs unrelated to task. Do NOT rewrite working code; identify remaining deliverables vs done.
3. Read ONLY listed `Context Files` for remaining work, via `rg -n` + <=80-line slices (never full files >150 lines or big JSON).
4. Implement remaining deliverables + missing xUnit tests per `AGENTS.md` (zero-alloc, EventBus, data/localization).
5. Verify quietly: `dotnet build Vaelmoor.sln -v q -nologo -clp:ErrorsOnly`; targeted test filter while iterating; full `dotnet test Vaelmoor.sln --nologo -v q` once at end. Pipe noisy output to `| tail -25`.
6. Mark `[x]` in `TASKS.md`. Do NOT run `git commit`.
7. Output ONLY (<=4 lines): modified paths, `dotnet test` status, and `feat(scope): description (T#.#)`.
