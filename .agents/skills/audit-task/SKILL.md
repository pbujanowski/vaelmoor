---
name: audit-task
description: Audits branch against AGENTS.md and active task spec before PR/merge.
---

Target: `$ARGUMENTS`; if empty, derive from branch `feat/t#.#`.

1. Do NOT re-read `AGENTS.md` (auto-loaded). Batch: read `docs/tasks/<task>.md`, grep task line in `TASKS.md`, `git status -s`, `git diff main --stat`.
2. Inspect `git diff main` in <=100-line slices (per file/range); audit invariants: zero-alloc `Update`/`Draw`, pure-data components, `EventBus` decoupling, no mouse input, localized strings, `[x]` in `TASKS.md`.
3. Fix violations + missing edge-case tests in `tests/Vaelmoor.Tests`; keep edits minimal.
4. Verify quietly: `dotnet build Vaelmoor.sln -c Release -v q -nologo -clp:ErrorsOnly` and `dotnet test Vaelmoor.sln -c Release --nologo -v q` (pipe to `| tail -25`).
5. Output ONLY terse pass/fail report (<=5 lines) + `fix(scope): ...` commit block if fixes applied.
