---
name: add-content
description: Adds items, relics, quests, enemies, dialogue, or zones via JSON + localization, no C# engine changes.
---

Use for data-only content reusing existing ECS mechanics:

1. **Minimal Reads:** do NOT re-read `AGENTS.md` (auto-loaded). Read the task spec + ONLY the target `Data/**/*.json` schema section. NEVER read `en.json`/`pl.json` or `manifest.json` whole (~45KB each): `rg -n -C2` nearby keys/IDs and insert with targeted `edit`.
2. **Author Content:** follow existing ID conventions, balanced stats, valid sprite/icon keys (verify via `rg -n` in `Data/Assets/manifest.json`). Add matching strings to BOTH `en.json` and `pl.json` with `{playerName}`/`{g:m|f}` tags where appropriate. Do NOT edit `Core/*.cs` or `Systems/*.cs` unless the task explicitly requires it. Obey the Anti-Slop Content Gate in `AGENTS.md` (twist, 2–3 sentence prose, lantern/dread link, playtest note).
3. **Validate:** parity compare keys with a one-line `python3` JSON check (report only missing/extra keys); run `dotnet test --filter FullyQualifiedName~AssetIntegrityTests --nologo -v q` and `dotnet test --filter FullyQualifiedName~Localization --nologo -v q` (pipe to `| tail -25`); full suite only if task requires it. Output terse summary (modified files, test status).
