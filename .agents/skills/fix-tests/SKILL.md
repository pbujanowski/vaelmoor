---
name: fix-tests
description: Diagnose and fix failing xUnit tests in Vaelmoor with minimal token usage and zero collateral edits.
---

# Fix Failing Tests Workflow

Follow these steps strictly to isolate and fix test failures without burning context on unrelated files:

1. **Isolate the Failure:**
   - Run `dotnet test Vaelmoor.sln --nologo -v q` (or `dotnet test --filter FullyQualifiedName~<TestName> --nologo -v q` if a test name was provided).
   - Capture ONLY the failing test name, assertion message, and exact file/line number from the stack trace.

2. **Read Minimal Context:**
   - Check `docs/CODEBASE_MAP.md` if the target production file exceeds 150 lines.
   - Read ONLY the failing test method (`offset`/`limit`) and the specific production method referenced in the failure. Do NOT scan the whole repository.

3. **Apply Surgical Fix:**
   - Fix the root cause (never weaken or delete a valid assertion unless a task specification explicitly changed the requirement).
   - Preserve `AGENTS.md` invariants: zero heap allocations in `Update()`/`Draw()`, no LINQ in hot paths, strict `VAELMOOR_BIBLE.md` palette/anchor rules.

4. **Verify:**
   - Re-run `dotnet test --filter FullyQualifiedName~<TestName> --nologo -v q` until green.
   - Run `dotnet test Vaelmoor.sln --nologo -v q` once to confirm zero regressions.
