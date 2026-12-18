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
        Assert.Equal(2, PlayerProfileRules.ClampVariant(99));
        Assert.Equal(0, PlayerProfileRules.ClampVariant(-4));
        Assert.Equal("Aldric", PlayerProfileRules.NormalizeName("   "));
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
    public void NewGamePlusCarriesProfileOver()
    {
        EntityManager entities = new();
        EventBus events = new();
        QuestService quests = new(entities, events, new Dictionary<string, QuestDefinition>(), new Dictionary<string, EnemyDefinition>());
        InventoryService inventory = new(entities, new Dictionary<string, ItemDefinition>());
        SaveService service = new(entities, quests, inventory, _directory);

        try
        {
            SaveData current = new()
            {
                ClassId = "Stalker",
                PlayerName = "Ysolde",
                Gender = CharacterGender.Female,
                AppearanceVariant = 1,
            };

            SaveData? next = service.CreateNewGamePlusSave(current);
            Assert.NotNull(next);
            Assert.Equal("Ysolde", next!.PlayerName);
            Assert.Equal(CharacterGender.Female, next.Gender);
            Assert.Equal(1, next.AppearanceVariant);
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

            // Down to appearance, cycle to variant 2.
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
