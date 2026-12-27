---
name: check-hygiene
description: Fast pre-commit check of Vaelmoor invariants, localization parity, assets, build/tests.
---

Audit STAGED/WORKING changes only (`git status --short`, `git diff --name-only`); never read untouched files.

1. **Hot-Path Alloc Guard:** in modified `Systems/*.cs`/`UI/*.cs`, locate `Update(`/`Draw(` via `rg -n` and inspect only those slices for `System.Linq`, `.ToList()`, `.ToArray()`, `new ` ref types, `$"..."`, `string.Format(`.
2. **Localization Parity:** if `Data/Localization/en.json`/`pl.json` or UI keys changed, verify key parity + valid `{playerName}`/`{g:m|f}` tokens WITHOUT printing files whole: use `rg -n` on changed keys or a one-line `python3` JSON key-diff check; print only missing/extra keys.
3. **Data/Asset Integrity:** if `Data/Items/*.json`, `Data/Zones/zones.json`, or `tools/art_pipeline/generate_assets.py` changed, `rg -n` referenced sprite keys against `Data/Assets/manifest.json`; print mismatches only.
4. **Verify:** `dotnet build Vaelmoor.sln -v q -nologo -clp:ErrorsOnly` and `dotnet test Vaelmoor.sln --nologo -v q` (pipe to `| tail -25`). Report concise pass/fail.
