---
name: implement-task
description: Implements one docs/tasks/ task per AGENTS.md, verifies build/tests, outputs commit message.
---

Target: `$ARGUMENTS`; if empty, grep first unchecked `[ ]` in `TASKS.md`.

1. Do NOT re-read `AGENTS.md` (auto-loaded). Read `docs/tasks/<task>.md` once; grep its `TASKS.md` line. Batch with `git branch --show-current`.
2. If on `main`, create/checkout `feat/<task-id-lowercase>` (e.g. `feat/t10.2`).
3. Read ONLY listed `Context Files`, and only needed slices: `rg -n` symbol/key first, then read <=80 lines (never full files >150 lines or big JSON). No historical task files.
4. Implement all deliverables + xUnit tests (core + edge cases) per `AGENTS.md`. Prefer targeted `edit`; batch independent edits.
5. Verify quietly: `dotnet build Vaelmoor.sln -v q -nologo -clp:ErrorsOnly`; targeted `dotnet test --filter FullyQualifiedName~<Area> --nologo -v q` while iterating; full `dotnet test Vaelmoor.sln --nologo -v q` once at end. Pipe noisy output to `| tail -25`.
6. Mark `[x]` for the task in `TASKS.md` via targeted `edit`. Do NOT run `git commit`.
7. Output ONLY (<=4 lines): modified paths, `dotnet test` status, and `feat(scope): description (T#.#)`.
