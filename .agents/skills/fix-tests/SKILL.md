---
name: fix-tests
description: Diagnoses and fixes failing xUnit tests with minimal context and zero collateral edits.
---

1. **Isolate:** run `dotnet test Vaelmoor.sln --nologo -v q` (or `--filter FullyQualifiedName~<TestName> --nologo -v q`) piped to `| tail -40`; capture ONLY failing test name, assertion message, file/line.
2. **Minimal Context:** do NOT re-read `AGENTS.md` (auto-loaded). `rg -n` failing test method in its test file and referenced production symbol; read only those <=80-line slices. Check `docs/CODEBASE_MAP.md` via `rg -n` only if file >150 lines. Never scan unrelated files.
3. **Surgical Fix:** fix root cause (never weaken/delete valid assertion unless task spec changed requirement). Preserve zero-alloc `Update`/`Draw`, no LINQ in hot paths, `VAELMOOR_BIBLE.md` palette/anchor rules.
4. **Verify:** rerun filtered test until green, then full `dotnet test Vaelmoor.sln --nologo -v q` once (pipe to `| tail -25`).
