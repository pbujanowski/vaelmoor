---
name: implement-task
description: Implements a single task from docs/tasks/ following AGENTS.md, runs build/tests, and outputs a commit message.
---

Target task: `$ARGUMENTS` (if empty, find the first unchecked `[ ]` task in `TASKS.md`).

1. Read `AGENTS.md`, `TASKS.md`, and `docs/tasks/<task>.md` in a single parallel batch.
2. Check git branch; if on `main`, create and checkout `feat/<task-id-lowercase>` (e.g., `feat/t10.2`).
3. **Token Discipline:** Read ONLY the `Context Files` listed in the task spec. For any file over 250 lines, NEVER read it in full—use `grep` first and read 80–120 line slices around matches.
4. Implement all deliverables strictly following `AGENTS.md` and add/update unit tests in `tests/Vaelmoor.Tests`.
5. Verify with quiet output: `dotnet build Vaelmoor.sln -v q && dotnet test Vaelmoor.sln --nologo -v q`.
6. Mark `[x]` in `TASKS.md`. Do NOT run `git commit`.
7. Output ONLY (max 4 lines): modified file paths, `dotnet test` status, and a `feat(scope): description (T#.#)` commit message block.
