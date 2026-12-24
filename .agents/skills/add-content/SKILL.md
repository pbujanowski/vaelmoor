---
name: add-content
description: Add new items, relics, quests, enemies, dialogue, or zones via JSON data and localization without modifying C# engine systems.
---

# Data-Only Content Addition Workflow

Use this skill when adding game content (items, relics, quests, NPC dialogues, enemies, or zones) that reuses existing ECS mechanics:

1. **Read Schema & Map Only:**
   - Read `AGENTS.md` and ONLY the specific `Data/**/*.json` file(s) being extended (plus `Data/Localization/en.json` and `Data/Localization/pl.json`).
   - Do NOT modify `Core/*.cs` or `Systems/*.cs` unless an explicit C# task specification requires it.

2. **Author Content & Bilingual Text:**
   - Add the new JSON entry following existing ID naming conventions, balanced stats, and valid sprite/icon keys from `Data/Assets/manifest.json`.
   - Add matching localization strings to **both** `en.json` and `pl.json` using `{playerName}` and `{g:m|f}` gender tags where appropriate.

3. **Validate Data Integrity:**
   - Run `dotnet test --filter FullyQualifiedName~AssetIntegrityTests --nologo -v q` and `dotnet test --filter FullyQualifiedName~Localization --nologo -v q` (or `dotnet test Vaelmoor.sln --nologo -v q`) to verify deserialization, key parity, and asset references.
