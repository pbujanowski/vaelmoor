# Character Art Review Checklist (Phase 12)

Use this checklist for every change to player character sprites, appearance presets, headgear, hair, beards or silhouette proportions. It is **required alongside the automated tests** (`CharacterSilhouetteTests`) before merging character art.

## How to review
1. Regenerate the review sheet from the repository root:
   ```bash
   python3 tools/art_pipeline/generate_character_contact_sheet.py
   ```
   This deterministically writes `docs/assets/review/phase12_character_presets.png`.
2. Open the sheet and inspect the full `128x128` grid **and** the `64x64` world-display preview strip at the bottom.
3. Run `dotnet test Vaelmoor.sln --nologo -v q` and confirm `CharacterSilhouetteTests` passes.
4. Commit the regenerated contact sheet with the sprite/generator change.

## Human review gates
- [ ] **64px readability:** every class × gender × preset × direction reads as a character at 64x64; limbs, weapon/shield, face and silhouette are not muddy blobs.
- [ ] **Class identity:** Vanguard = armoured shield-bearer, Stalker = hooded compact dagger fighter, WitchHunter = coated/hatted crossbow marksman; classes stay distinguishable without relying on colour alone.
- [ ] **Silhouette gender cues:** male builds show broader shoulders/upper torso, straighter waist/hip and jaw/beard; female builds show narrower shoulders/waist, waist-to-hip flare, visible tied hair/braid edge; cues remain visible under helmet, hood and hat.
- [ ] **Preset distinctness:** all 8 presets per class/gender are visibly different in shape/accessories and palette; no duplicates and no colour-swap-only copies.
- [ ] **Head/face detail:** face opening, eyes, hair/headgear accent and male beard/jaw detail are present and readable; headgear never hides all gender cues.
- [ ] **No clipping or ambiguity:** no stray pixels, floating accessories, cut-off hair/beard, weapon/shield overlap errors, or faces lost in shadow.
- [ ] **No caricature or sexualized armor:** practical grimdark clothing/armour for both genders, no exaggerated anatomy, pin-up posing, bare midriff or fantasy cheesecake.
- [ ] **Style lock:** palette only (`docs/assets/vaelmoor_palette.hex`), hard binary alpha, clean dark outline, transparent corners, body height 84–96 px, feet at y≈108, centred on x≈64.
- [ ] **Sheet matches source:** the checked-in `phase12_character_presets.png` is regenerated from the current sprites and `CharacterSilhouetteTests.ContactSheetMatchesGeneratorAndIsSafeToReview` passes.
