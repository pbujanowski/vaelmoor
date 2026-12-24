# Vaelmoor Codebase Line Map
> Read this map before opening large files. Use `read(filePath, offset, limit)` instead of reading whole files.

## Core & Application Entry
- `src/Vaelmoor/VaelmoorGame.cs` (~970 lines):
  - Fields, Constants & Constructor: `L1–L148`
  - `LoadContent()` (services, data loaders, pipeline, overlays): `L150–L335`
  - `Update()` & `UnloadContent()`: `L337–L395`
  - Display & Viewport Sync (`ApplyDisplaySettings`, `RefreshViewportSize`): `L397–L475`
  - `Draw()` & `OnStateUpdate()` (MainMenu, Paused, Victory, Playing routing): `L477–L615`
  - Run Lifecycle (`HandleMainMenuCommand`, `StartContinuedRun`, `StartRun`, `SpawnPlayerIfNeeded`): `L617–L760`
  - `OnStateDraw()` & `ReturnToMainMenu()`: `L762–L845`
  - Player Creation & Starting Loadout (`CreatePlayer`, `ApplyStartingLoadout`): `L847–L970`
  - Event Handlers (`OnCampfireRested`, `OnPlayerDied`, `OnPlayerRespawned`, `OnShopRequested`): `L972–L1085`

## High-Traffic Systems
- `src/Vaelmoor/Systems/RenderSystem.cs` (~1595 lines):
  - Resolution, Lantern, Spark & Reticle Constants / Colors: `L18–L124`
  - Fields & `RenderSystem(...)` Constructor: `L125–L240`
  - Darkness & Light Helpers (`GetDarknessLevel`, `WorldToScreen`, `CreateRadialTexture`): `L242–L350`
  - Pixel Snapping, Frame Rects & Directional Anchors (`GetSourceRectangle`, `GetMainHandAnchor`): `L352–L560`
  - Y-Sort Buffer & Comparer (`GetSortY`, `CollectRenderEntries`, `SortRenderEntries`): `L562–L642`
  - `Update(float dt)` & `Draw()` (Y-sorted world pass): `L644–L792`
  - `DrawDarknessOverlay()` & `DrawFloor()`: `L794–L948`
  - Gear, Armor & Lantern Glow Rendering (`DrawDetachedGear`, `DrawArmorOverlay`, `DrawLanternGlowIfLit`): `L1012–L1190`
  - Guard-Clank Sparks (`OnGuardClank`, `AdvanceSparks`, `DrawSparks`): `L1192–L1256`
  - World-Space Prompts & NPC Nameplates (`DrawInteractionOverlaysScreenSpace`, `FindClosestInteractableEntity`): `L1258–L1595`

## UI & HUD
- `src/Vaelmoor/UI/HudRenderer.cs` (~1280 lines):
  - Scale, Layout Constants, Colors & Fields: `L25–L192`
  - `HudRenderer(...)` Constructor & State Properties: `L194–L302`
  - Layout Anchors & Overlay Text Helpers (`AnchorTopRight`, `GetTutorialPromptBounds`, `DrawOverlayText`): `L304–L495`
  - Inventory Selection & Equipped Gear Helpers (`Update`, `TryUseSelectedItem`, `ResolveEquippedSlot`, `GetLanternGearState`): `L497–L735`
  - `Draw()`, `DrawGameOver()` & `DrawVictory()`: `L737–L885`
  - `DrawBossBar()`, `BeginUiBatch()` & `RefreshStaticLabels()`: `L887–L1025`
  - Gear/Relic Label Cache & Legend/Onboarding State (`RefreshGearLabelsIfNeeded`, `DrawOnboardingPrompt`, `DrawControlLegend`): `L1027–L1265`
  - `DrawVitals()`, `DrawQuestTracker()`, `DrawActiveGearWidget()` & `DrawInventory()`: `L1267–L1475`
  - Wayfinding & Built-In Pixel Font Glyphs (`UpdateWayfinding`, `CreateGlyphs`): `L1477–L1680`

## UI & Overlays (Extended)
- `src/Vaelmoor/UI/DialogueOverlay.cs` (~265 lines):
  - `DialogueKind` Enum & `DialogueOption` Struct: `L1–L40`
  - Option Constants, Fields & State Properties: `L42–L118`
  - `ShowDialogue(...)`, `ShowBranchDialogue(...)` & `Show(...)`: `L120–L184`
  - `Update(...)`, `MoveSelection(...)`, `Confirm()` & `Hide()`: `L186–L266`
- `src/Vaelmoor/UI/DialogueRenderer.cs` (~265 lines):
  - Fields & Constructor: `L17–L73`
  - `Draw()` (panel sizing, wrapped lines, objective & options): `L75–L186`
  - `ResolveOptionLabel(...)`, `RefreshCachedLines(...)` & `WrapLines(...)`: `L188–L265`
- `src/Vaelmoor/UI/ShopOverlay.cs` (~435 lines):
  - `Tab` Enum, Fields & Constructor: `L16–L104`
  - `OpenForNpc(...)`, `Open(...)`, `Close()` & `MoveSelection(...)`: `L106–L178`
  - `Update(...)`, `TryPrimaryAction()`, `TrySellSelected()` & `TryForge()`: `L180–L264`
  - `Draw()`, `DrawForgeInfo(...)` & Item Icon Helpers: `L266–L435`
- `src/Vaelmoor/UI/BestiaryOverlay.cs` (~405 lines):
  - Constants, Fields & Constructor: `L15–L85`
  - `Toggle()`, `ScrollLines(...)` & `Update(...)`: `L87–L165`
  - `Draw()` & `DrawDetailPane(...)` (scissor clip & scroll): `L167–L335`
  - `DrawWrappedText(...)` & Label Cache Helpers: `L337–L405`
- `src/Vaelmoor/UI/JournalOverlay.cs` (~805 lines):
  - `JournalTab`, `JournalMapMarkerKind` & `JournalMapMarker`: `L12–L47`
  - Constants, Fields & Constructor: `L49–L165`
  - State Properties, `Open()`, `Close()`, `SelectQuest(...)` & `SetTab(...)`: `L167–L295`
  - `Update(...)`, `EnsureMapSnapshot()` & `Draw()`: `L297–L415`
  - `DrawTabs(...)`, `DrawQuests(...)` & `DrawMap(...)`: `L417–L585`
  - `RebuildQuestCache()`, `BuildQuestDetails(...)` & `BuildMapSnapshot(...)`: `L587–L805`

## Services & World Loading
- `src/Vaelmoor/Services/ZoneLoaderService.cs` (~1165 lines):
  - Data Models (`ZoneDefinition`, `ZonePortalDefinition`, `ZoneNpcDefinition`, `ZonePropDefinition`, `ZoneMapLayout`): `L12–L335`
  - Constants & `LoadZones(...)`: `L340–L475`
  - `ParseLayout(...)` (PNG pixel decoding): `L500–L575`
  - `SpawnZone(...)` (walls, enemies, elites, boss selection): `L577–L715`
  - Spawners (`SpawnPortals`, `SpawnCampfires`, `SpawnWorldProps`, `CreateWorldProp`, `SpawnNamedNpcs`): `L810–L1025`
  - Pixel Classifier & JSON DTO Parsers (`ClassifyPixel`, `TryCreateDefinition`, `CopyProps`): `L1045–L1350`

## Art & Audio Pipeline
- `tools/art_pipeline/generate_assets.py` (~1830 lines):
  - Constants, Palette & `Canvas` Raster Primitives (`shade`, `outline`, `write_png`): `L31–L305`
  - Humanoid Builder & Directional Renderers (`CharacterBuild`, `draw_humanoid`, `_draw_humanoid_up`, `_draw_humanoid_side`): `L310–L745`
  - Character Presets & Accessories (`_apply_character_details`): `L747–L965`
  - Enemy & Boss Generators (`draw_direwolf`, `draw_mireghoul`, `draw_shadowstalker`, `draw_cursedstag`, `draw_swamplurker`, `draw_boss_mire_sovereign`): `L967–L1355`
  - Weapons, Shields, Item Icons & Modular Armor (`draw_wpn_*`, `draw_icon_*`, `draw_armor_*`): `L1357–L1680`
  - World Props & Seamless Ground/Wall Tiles (`draw_campfire`, `draw_bear_trap`, `draw_ground`, `draw_wall`, `validate_floor_seams`): `L1682–L1920`
  - `build_sprites()` Registry: `L1922–L2145`
  - Audio Synthesis & `main()` Entry Point (`build_audio`, `main`): `L2147–L2540`
