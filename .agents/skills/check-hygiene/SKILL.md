---
name: check-hygiene
description: Fast pre-commit hygiene check for Vaelmoor invariants (zero-GC hot paths, localization parity, asset manifest, and build/test status).
---

# Pre-Commit Hygiene Check

Perform a fast, targeted audit of modified files (`git status --short` / `git diff --name-only`):

1. **Hot-Path Allocation Guard:**
   - Scan modified `Systems/*.cs` and `UI/*.cs` files inside `Update(` and `Draw(` methods for forbidden patterns: `System.Linq`, `.ToList()`, `.ToArray()`, `new ` reference types, string interpolation `$"..."`, or `string.Format(`.

2. **Localization Parity (`Data/Localization/en.json` & `pl.json`):**
   - If localization files or UI keys were touched, verify every key present in `en.json` exists in `pl.json` (and vice versa) with valid `{playerName}` / `{g:m|f}` tokens.

3. **Data & Asset Integrity:**
   - If `Data/Items/*.json`, `Data/Zones/zones.json`, or `tools/art_pipeline/generate_assets.py` changed, verify all referenced sprite keys exist in `Data/Assets/manifest.json`.

4. **Final Verification:**
   - Run `dotnet build Vaelmoor.sln -v q && dotnet test Vaelmoor.sln --nologo -v q` and report a concise pass/fail summary.
