---
name: implement-task
description: Creates a feature branch, implements a single task from docs/tasks/ following Vaelmoor's AGENTS.md rules, verifies build/tests, and proposes a commit message.
---

1. Read `AGENTS.md`, `TASKS.md`, and the specified task file in `docs/tasks/` (e.g., `docs/tasks/T1.2.md`).
2. Before modifying any files, check the current git branch. If currently on `main`, create and checkout a new branch named `feat/<task-id-lowercase>` (e.g., `feat/t1.2`).
3. Implement ONLY the files and requirements listed in that task. Strictly follow all rules in `AGENTS.md` (zero heap allocations, no LINQ, no boxing in `Update()`/`Draw()`).
4. Write or update unit tests in `tests/Vaelmoor.Core.Tests` covering the new functionality and edge cases.
5. Run `dotnet build Vaelmoor.sln` and `dotnet test Vaelmoor.sln` and fix any warnings or errors until both pass cleanly.
6. Mark the completed task `[x]` in `TASKS.md`.
7. Do NOT run `git commit`. At the end of your summary, output a ready-to-use Conventional Commit message (e.g., `feat(scope): description (T#.#)`) inside a code block.
