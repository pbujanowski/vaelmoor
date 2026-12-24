using System.Text.Json;

using Microsoft.Xna.Framework.Input;

using Vaelmoor.Components;
using Vaelmoor.Models;
using Vaelmoor.Services;
using Vaelmoor.UI;

using Xunit;

namespace Vaelmoor.Tests;

public sealed class CharacterCreatorTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "vaelmoor-creator-tests-" + Guid.NewGuid().ToString("N"));

    public CharacterCreatorTests()
    {
        Directory.CreateDirectory(_directory);
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public void ProfileRulesClampVariantsAndBuildDistinctSpriteKeys()
    {
        string male = PlayerProfileRules.GetSpriteBaseKey("Vanguard", CharacterGender.Male, 0);
        string female = PlayerProfileRules.GetSpriteBaseKey("Vanguard", CharacterGender.Female, 2);

        Assert.Equal("player_vanguard_male_1", male);
        Assert.Equal("player_vanguard_female_3", female);
        Assert.NotEqual(male, female);
        Assert.Equal(7, PlayerProfileRules.ClampVariant(99));
        Assert.Equal(0, PlayerProfileRules.ClampVariant(-4));
        Assert.Equal("Aldric", PlayerProfileRules.NormalizeName("   "));

        for (int variant = 0; variant < PlayerProfileRules.AppearanceVariantCount; variant++)
        {
            Assert.Equal($"player_vanguard_male_{variant + 1}", PlayerProfileRules.GetSpriteBaseKey(PlayerClass.Vanguard, CharacterGender.Male, variant));
            Assert.Equal($"player_witchhunter_female_{variant + 1}", PlayerProfileRules.GetSpriteBaseKey("WitchHunter", CharacterGender.Female, variant));
        }
    }

    [Fact]
    public void FormatForPlayerSubstitutesNameAndAgreementAndClearsOnLanguageSwitch()
    {
        File.WriteAllText(Path.Combine(_directory, "en.json"), "{\"greet\": \"{playerName}, {g:brother|sister}.\"}");
        File.WriteAllText(Path.Combine(_directory, "pl.json"), "{\"greet\": \"{playerName}, {g:gotowy|gotowa}.\"}");
        LocalizationService service = LocalizationService.Load(_directory, "en");

        Assert.Equal("Aldric, brother.", service.FormatForPlayer("greet", "Aldric", CharacterGender.Male));
        Assert.Equal("Maren, sister.", service.FormatForPlayer("greet", "Maren", CharacterGender.Female));
        Assert.Same(service.FormatForPlayer("greet", "Aldric", CharacterGender.Male), service.FormatForPlayer("greet", "Aldric", CharacterGender.Male));

        Assert.True(service.SetLanguage("pl"));
        Assert.Equal("Maren, gotowa.", service.FormatForPlayer("greet", "Maren", CharacterGender.Female));
        Assert.Equal("Aldric, gotowy.", service.FormatForPlayer("greet", "Aldric", CharacterGender.Male));
    }

    [Fact]
    public void SaveRoundTripPersistsProfileAndUpdatesPlayerSprite()
    {
        EntityManager entities = new();
        EventBus events = new();
        QuestService quests = new(entities, events, new Dictionary<string, QuestDefinition>(), new Dictionary<string, EnemyDefinition>());
        InventoryService inventory = new(entities, new Dictionary<string, ItemDefinition>());
        SaveService service = new(entities, quests, inventory, _directory);

        try
        {
            int player = entities.CreateEntity();
            entities.AddComponent(player, new StatsComponent("WitchHunter", DefensiveStyle.SnapShotDodge));
            entities.AddComponent(player, new SkillComponent());
            entities.AddComponent(player, new SpriteComponent("player_witchhunter"));
            entities.AddComponent(player, new PlayerProfileComponent("Rowena", CharacterGender.Female, 2));

            SaveData? captured = service.Capture(player);
            Assert.NotNull(captured);
            Assert.Equal("Rowena", captured!.PlayerName);
            Assert.Equal(CharacterGender.Female, captured.Gender);
            Assert.Equal(2, captured.AppearanceVariant);

            Assert.True(service.Save(captured));
            SaveData? loaded = service.Load();
            Assert.NotNull(loaded);
            Assert.Equal("Rowena", loaded!.PlayerName);
            Assert.Equal(CharacterGender.Female, loaded.Gender);
            Assert.Equal(2, loaded.AppearanceVariant);

            entities.GetPool<SpriteComponent>().Get(player).TextureKey = "legacy";
            entities.GetPool<PlayerProfileComponent>().Get(player) = new PlayerProfileComponent("Old", CharacterGender.Male, 0);
            Assert.True(service.Apply(player, loaded));
            Assert.Equal("player_witchhunter_female_3", entities.GetPool<SpriteComponent>().Get(player).TextureKey);
            Assert.Equal(CharacterGender.Female, entities.GetPool<PlayerProfileComponent>().Get(player).Gender);
        }
        finally
        {
            service.Dispose();
            quests.Dispose();
        }
    }

    [Fact]
    public void SaveApplyPreservesAllEightPresetsClampsOutOfRangeAndLoadsOldSaves()
    {
        EntityManager entities = new();
        EventBus events = new();
        QuestService quests = new(entities, events, new Dictionary<string, QuestDefinition>(), new Dictionary<string, EnemyDefinition>());
        InventoryService inventory = new(entities, new Dictionary<string, ItemDefinition>());
        SaveService service = new(entities, quests, inventory, _directory);

        try
        {
            int player = entities.CreateEntity();
            entities.AddComponent(player, new StatsComponent("Vanguard", DefensiveStyle.ParryBlock));
            entities.AddComponent(player, new SkillComponent());
            entities.AddComponent(player, new SpriteComponent("player_vanguard"));
            entities.AddComponent(player, new PlayerProfileComponent("Maren", CharacterGender.Female, 0));

            for (int variant = 0; variant < PlayerProfileRules.AppearanceVariantCount; variant++)
            {
                entities.GetPool<PlayerProfileComponent>().Get(player) = new PlayerProfileComponent("Maren", CharacterGender.Female, variant);
                SaveData captured = Assert.IsType<SaveData>(service.Capture(player));
                Assert.Equal(variant, captured.AppearanceVariant);
                Assert.True(service.Save(captured));

                SaveData loaded = Assert.IsType<SaveData>(service.Load());
                Assert.Equal(variant, loaded.AppearanceVariant);

                entities.GetPool<SpriteComponent>().Get(player).TextureKey = "stale";
                Assert.True(service.Apply(player, loaded));
                Assert.Equal(variant, entities.GetPool<PlayerProfileComponent>().Get(player).AppearanceVariant);
                Assert.Equal($"player_vanguard_female_{variant + 1}", entities.GetPool<SpriteComponent>().Get(player).TextureKey);
            }

            SaveData outOfRange = Assert.IsType<SaveData>(service.Capture(player));
            outOfRange.AppearanceVariant = 99;
            Assert.True(service.Save(outOfRange));
            SaveData clamped = Assert.IsType<SaveData>(service.Load());
            Assert.True(service.Apply(player, clamped));
            Assert.Equal(7, entities.GetPool<PlayerProfileComponent>().Get(player).AppearanceVariant);
            Assert.Equal("player_vanguard_female_8", entities.GetPool<SpriteComponent>().Get(player).TextureKey);

            service.ActiveSlotId = string.Empty;
            foreach (string staleSave in Directory.EnumerateFiles(_directory, "save_*.json"))
            {
                File.Delete(staleSave);
            }
            File.WriteAllText(service.SaveFilePath, "{ \"version\": 1, \"classId\": \"Vanguard\" }");
            SaveData legacy = Assert.IsType<SaveData>(service.Load());
            Assert.Equal(0, legacy.AppearanceVariant);
            Assert.Equal(CharacterGender.Male, legacy.Gender);
            entities.GetPool<SpriteComponent>().Get(player).TextureKey = "stale";
            Assert.True(service.Apply(player, legacy));
            Assert.Equal(0, entities.GetPool<PlayerProfileComponent>().Get(player).AppearanceVariant);
            Assert.Equal("player_vanguard_male_1", entities.GetPool<SpriteComponent>().Get(player).TextureKey);
        }
        finally
        {
            service.Dispose();
            quests.Dispose();
        }
    }

    [Fact]
    public void NewGamePlusCarriesEveryProfilePresetOver()
    {
        EntityManager entities = new();
        EventBus events = new();
        QuestService quests = new(entities, events, new Dictionary<string, QuestDefinition>(), new Dictionary<string, EnemyDefinition>());
        InventoryService inventory = new(entities, new Dictionary<string, ItemDefinition>());
        SaveService service = new(entities, quests, inventory, _directory);

        try
        {
            for (int variant = 0; variant < PlayerProfileRules.AppearanceVariantCount; variant++)
            {
                SaveData current = new()
                {
                    ClassId = "Stalker",
                    PlayerName = "Ysolde",
                    Gender = CharacterGender.Female,
                    AppearanceVariant = variant,
                };

                SaveData? next = service.CreateNewGamePlusSave(current);
                Assert.NotNull(next);
                Assert.Equal("Ysolde", next!.PlayerName);
                Assert.Equal(CharacterGender.Female, next.Gender);
                Assert.Equal(variant, next.AppearanceVariant);
            }
        }
        finally
        {
            service.Dispose();
            quests.Dispose();
        }
    }

    [Fact]
    public void CreatorNavigatesRowsAndEditsNameWithKeyboard()
    {
        FakeInputSource source = new();
        InputService input = new(source);
        MainMenuOverlay menu = new();

        try
        {
            menu.OpenClassSelect();
            Step(input, menu, source, Keys.None);

            // Class row: right cycles to Stalker.
            Step(input, menu, source, Keys.D);
            Assert.Equal(PlayerClass.Stalker, menu.SelectedClass);

            // Down to gender, toggle to female.
            Step(input, menu, source, Keys.S);
            Step(input, menu, source, Keys.D);
            Assert.Equal(CharacterGender.Female, menu.SelectedGender);

            // Down to appearance, cycle to preset 2.
            Step(input, menu, source, Keys.S);
            Step(input, menu, source, Keys.D);
            Assert.Equal(2, menu.SelectedAppearanceVariant);

            // Down to name, confirm enters editing, type a name, backspace, confirm.
            Step(input, menu, source, Keys.S);
            Step(input, menu, source, Keys.Enter);
            Assert.True(menu.IsNameEditing);
            Step(input, menu, source, Keys.A);
            Step(input, menu, source, Keys.B);
            Step(input, menu, source, Keys.Back);
            Assert.Equal("Aldrica", menu.SelectedPlayerName);
            Step(input, menu, source, Keys.Enter);
            Assert.False(menu.IsNameEditing);
            Assert.Equal("Aldrica", menu.SelectedPlayerName);
        }
        finally
        {
            menu.Dispose();
        }
    }

    [Fact]
    public void CreatorCyclesAllEightLocalizedPresetsAndTogglesPreviewDirection()
    {
        string localizationDirectory = Path.Combine(AppContext.BaseDirectory, DataLoader.DataDirectoryName, "Localization");
        Dictionary<string, string> english = ReadJson(Path.Combine(localizationDirectory, "en.json"));
        Dictionary<string, string> polish = ReadJson(Path.Combine(localizationDirectory, "pl.json"));
        LocalizationService localization = LocalizationService.Load(localizationDirectory, "en");
        FakeInputSource source = new();
        InputService input = new(source);
        MainMenuOverlay menu = new(localization);

        try
        {
            menu.OpenClassSelect();
            Step(input, menu, source, Keys.None);

            Assert.Equal(PlayerClass.Vanguard, menu.SelectedClass);
            Assert.Equal(CharacterGender.Male, menu.SelectedGender);
            Assert.Equal(1, menu.SelectedAppearanceVariant);
            Assert.Equal(english["menu.creator.appearance.vanguard.male.1"], menu.SelectedAppearanceName);
            Assert.Equal("player_vanguard_male_1_down", menu.PreviewKey);

            Step(input, menu, source, Keys.S);
            Step(input, menu, source, Keys.S);
            Assert.Equal(2, menu.CreatorRow);

            for (int preset = 2; preset <= PlayerProfileRules.AppearanceVariantCount; preset++)
            {
                Step(input, menu, source, Keys.D);
                Assert.Equal(preset, menu.SelectedAppearanceVariant);
                Assert.Equal(english[$"menu.creator.appearance.vanguard.male.{preset}"], menu.SelectedAppearanceName);
                Assert.Equal($"player_vanguard_male_{preset}_down", menu.PreviewKey);
            }

            Step(input, menu, source, Keys.D);
            Assert.Equal(1, menu.SelectedAppearanceVariant);
            Assert.Equal("player_vanguard_male_1_down", menu.PreviewKey);

            Step(input, menu, source, Keys.S);
            Step(input, menu, source, Keys.S);
            Step(input, menu, source, Keys.D);
            Assert.Equal(PlayerClass.Stalker, menu.SelectedClass);
            Step(input, menu, source, Keys.S);
            Step(input, menu, source, Keys.D);
            Assert.Equal(CharacterGender.Female, menu.SelectedGender);
            Step(input, menu, source, Keys.S);
            Assert.Equal(english["menu.creator.appearance.stalker.female.1"], menu.SelectedAppearanceName);
            Assert.Equal("player_stalker_female_1_down", menu.PreviewKey);

            Step(input, menu, source, Keys.Q);
            Assert.Equal("up", menu.PreviewDirection);
            Assert.Equal(1, menu.PreviewDirectionIndex);
            Assert.Equal("player_stalker_female_1_up", menu.PreviewKey);
            Assert.Equal(english["menu.creator.preview.up"], menu.PreviewDirectionLabel);
            Assert.Null(menu.PreviewTexture);

            Step(input, menu, source, Keys.Q);
            Assert.Equal("side", menu.PreviewDirection);
            Assert.Equal("player_stalker_female_1_side", menu.PreviewKey);
            Assert.Equal(english["menu.creator.preview.side"], menu.PreviewDirectionLabel);

            Assert.True(localization.SetLanguage("pl"));
            Assert.Equal(polish["menu.creator.appearance.stalker.female.1"], menu.SelectedAppearanceName);
            Assert.Equal(polish["menu.creator.preview.side"], menu.PreviewDirectionLabel);
        }
        finally
        {
            menu.Dispose();
        }
    }

    [Fact]
    public void LocalizedAppearanceNamesExistInBothLanguagesAndAreMeaningful()
    {
        string localizationDirectory = Path.Combine(AppContext.BaseDirectory, DataLoader.DataDirectoryName, "Localization");
        Dictionary<string, string> english = ReadJson(Path.Combine(localizationDirectory, "en.json"));
        Dictionary<string, string> polish = ReadJson(Path.Combine(localizationDirectory, "pl.json"));

        Assert.True(english.ContainsKey("menu.creator.appearanceValue"));
        Assert.True(polish.ContainsKey("menu.creator.appearanceValue"));
        Assert.False(english["menu.creator.appearanceValue"].Contains("Preset", StringComparison.OrdinalIgnoreCase));
        Assert.False(polish["menu.creator.appearanceValue"].Contains("Preset", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("{1}", english["menu.creator.appearanceValue"]);

        foreach (string characterClass in new[] { "vanguard", "stalker", "witchhunter" })
        {
            foreach (string gender in new[] { "male", "female" })
            {
                HashSet<string> editableEnglish = new(StringComparer.Ordinal);
                HashSet<string> editablePolish = new(StringComparer.Ordinal);

                for (int preset = 1; preset <= PlayerProfileRules.AppearanceVariantCount; preset++)
                {
                    string key = $"menu.creator.appearance.{characterClass}.{gender}.{preset}";
                    Assert.True(english.TryGetValue(key, out string? enName), $"Missing English appearance name '{key}'.");
                    Assert.True(polish.TryGetValue(key, out string? plName), $"Missing Polish appearance name '{key}'.");
                    Assert.False(string.IsNullOrWhiteSpace(enName));
                    Assert.False(string.IsNullOrWhiteSpace(plName));
                    Assert.False(enName!.Contains("Preset", StringComparison.OrdinalIgnoreCase));
                    Assert.False(enName.Contains("Variant", StringComparison.OrdinalIgnoreCase));
                    Assert.False(plName!.Contains("Preset", StringComparison.OrdinalIgnoreCase));
                    Assert.False(plName.Contains("Wariant", StringComparison.OrdinalIgnoreCase));
                    Assert.NotEqual(enName, plName);
                    editableEnglish.Add(enName);
                    editablePolish.Add(plName);
                }

                Assert.Equal(PlayerProfileRules.AppearanceVariantCount, editableEnglish.Count);
                Assert.Equal(PlayerProfileRules.AppearanceVariantCount, editablePolish.Count);
            }
        }
    }

    [Fact]
    public void HeadlessCreatorKeepsPreviewKeysAndFallbackNamesWithoutATexture()
    {
        MainMenuOverlay menu = new();

        try
        {
            menu.OpenClassSelect();
            Assert.Null(menu.PreviewTexture);
            Assert.Equal("menu.creator.appearance.vanguard.male.1", menu.SelectedAppearanceName);
            Assert.Equal("player_vanguard_male_1_down", menu.PreviewKey);
            Assert.Equal("down", menu.PreviewDirection);
            Assert.Equal("Front", menu.PreviewDirectionLabel);

            menu.CyclePreviewDirection(1);
            Assert.Equal("up", menu.PreviewDirection);
            Assert.Equal("Back", menu.PreviewDirectionLabel);
            Assert.Equal("player_vanguard_male_1_up", menu.PreviewKey);
            Assert.Null(menu.PreviewTexture);

            menu.CyclePreviewDirection(-1);
            Assert.Equal("down", menu.PreviewDirection);

            menu.SetSelectedClass(PlayerClass.WitchHunter);
            menu.SetCreatorProfile(CharacterGender.Female, 8, "Maren");
            Assert.Equal(8, menu.SelectedAppearanceVariant);
            Assert.Equal("menu.creator.appearance.witchhunter.female.8", menu.SelectedAppearanceName);
            Assert.Equal("player_witchhunter_female_8_down", menu.PreviewKey);
            Assert.Null(menu.PreviewTexture);
        }
        finally
        {
            menu.Dispose();
        }
    }

    private static Dictionary<string, string> ReadJson(string path)
    {
        Dictionary<string, string> data = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path))
            ?? throw new InvalidOperationException($"Could not parse '{path}'.");
        return data;
    }

    private static void Step(InputService input, MainMenuOverlay menu, FakeInputSource source, Keys key)
    {
        // Release then press so edge-triggered input fires exactly once per Step call.
        source.Keyboard = new KeyboardState();
        input.Update();
        menu.Update(0.016f, input);

        if (key != Keys.None)
        {
            source.Keyboard = new KeyboardState(key);
        }

        input.Update();
        menu.Update(0.016f, input);
    }

    private sealed class FakeInputSource : IInputSource
    {
        public KeyboardState Keyboard { get; set; }

        public MouseState Mouse { get; set; }

        public GamePadState GamePad { get; set; }

        public InputSnapshot Poll()
        {
            return new InputSnapshot
            {
                Keyboard = Keyboard,
                Mouse = Mouse,
                GamePad = GamePad,
            };
        }
    }
}
