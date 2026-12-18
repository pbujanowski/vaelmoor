---
name: resume-task
description: Resumes an interrupted task from docs/tasks/ after hitting a session/token limit, preserving partial work and minimizing token usage.
---

Target task: `$ARGUMENTS` (if empty, derive from current git branch `feat/t#.#` or first `[ ]` in `TASKS.md`).

1. In a single parallel batch, read `AGENTS.md` and `docs/tasks/<task>.md`, and run `git status -s` and `git diff --stat`.
2. Inspect `git diff` (in 100-line slices if large) ONLY for files already modified in the working tree to see what deliverables are completed vs. remaining. Do NOT rewrite already-working code.
3. **Token Discipline:** For remaining deliverables, read ONLY the listed `Context Files`. For any file over 250 lines, NEVER read it in full—use `grep` first and read 80–120 line slices around matches.
4. Implement the remaining deliverables and missing unit tests in `tests/Vaelmoor.Tests` strictly following `AGENTS.md`.
5. Verify with quiet output: `dotnet build Vaelmoor.sln -v q && dotnet test Vaelmoor.sln --nologo -v q`.
6. Mark `[x]` in `TASKS.md`. Do NOT run `git commit`.
7. Output ONLY (max 4 lines): modified file paths, `dotnet test` status, and a `feat(scope): description (T#.#)` commit message block.
