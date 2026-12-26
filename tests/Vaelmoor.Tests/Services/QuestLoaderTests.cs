using System.Text.Json;

using Vaelmoor.Services;

using Xunit;

namespace Vaelmoor.Tests.Services;

public sealed class QuestLoaderTests : IDisposable
{
    private readonly string _directory;

    public QuestLoaderTests()
    {
        _directory = Path.Combine(Path.Combine(Path.GetTempPath(), "vaelmoor-quests-" + Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(_directory);
    }

    public void Dispose()
    {
        Directory.Delete(_directory, recursive: true);
    }

    [Fact]
    public void DefaultLoadReadsShippedQuests()
    {
        IReadOnlyDictionary<string, QuestDefinition> quests = QuestLoader.LoadQuests();

        Assert.Equal(7, quests.Count);
        Assert.True(quests.ContainsKey("HuntTheDireWolves"));
        Assert.True(quests.ContainsKey("PurgeTheAshSwamp"));
        Assert.True(quests.ContainsKey("BreakTheBandits"));
        Assert.True(quests.ContainsKey("CutOffTheCult"));
        Assert.True(quests.ContainsKey("GatherGraveMoss"));
        Assert.True(quests.ContainsKey("HeartOfTheMire"));
        Assert.True(quests.ContainsKey("extinguishTheVoid"));
    }

    [Fact]
    public void ShippedQuestsExposeTheirObjectivesAndRewards()
    {
        IReadOnlyDictionary<string, QuestDefinition> quests = QuestLoader.LoadQuests();

        QuestDefinition hunt = quests["HuntTheDireWolves"];
        QuestObjectiveDefinition objective = Assert.Single(hunt.Objectives);
        Assert.Equal(QuestObjectiveType.KillArchetype, objective.Type);
        Assert.Equal("Beast", objective.TargetId);
        Assert.Equal(3, objective.RequiredCount);
        Assert.Equal(120, hunt.Rewards.XP);
        Assert.Equal(2, hunt.Rewards.ItemIds.Count);
        Assert.All(hunt.Rewards.ItemIds, itemId => Assert.Equal("LanternOil", itemId));
        Assert.Equal(string.Empty, hunt.PrerequisiteQuestId);

        QuestDefinition purge = quests["PurgeTheAshSwamp"];
        Assert.Equal("HuntTheDireWolves", purge.PrerequisiteQuestId);
        Assert.Equal(QuestObjectiveType.KillArchetype, Assert.Single(purge.Objectives).Type);
        Assert.Equal("Monster", purge.Objectives[0].TargetId);
        Assert.Equal(5, purge.Objectives[0].RequiredCount);

        QuestDefinition cult = quests["CutOffTheCult"];
        Assert.Equal("BreakTheBandits", cult.PrerequisiteQuestId);
        Assert.Equal(QuestObjectiveType.KillEnemy, Assert.Single(cult.Objectives).Type);
        Assert.Equal("CultistAcolyte", cult.Objectives[0].TargetId);

        QuestDefinition heart = quests["HeartOfTheMire"];
        Assert.Equal("GatherGraveMoss", heart.PrerequisiteQuestId);
        Assert.True(heart.CompletesCampaign);

        QuestDefinition finale = quests["extinguishTheVoid"];
        Assert.Equal("PurgeTheAshSwamp", finale.PrerequisiteQuestId);
        Assert.True(finale.CompletesCampaign);
        Assert.Equal(QuestObjectiveType.KillEnemy, Assert.Single(finale.Objectives).Type);
        Assert.Equal("VoidShepherd", finale.Objectives[0].TargetId);
        Assert.Equal(2, finale.Branches.Count);

        QuestDefinition gather = quests["GatherGraveMoss"];
        QuestObjectiveDefinition collect = Assert.Single(gather.Objectives);
        Assert.Equal(QuestObjectiveType.CollectItem, collect.Type);
        Assert.Equal("GraveMoss", collect.TargetId);
        Assert.Equal(2, collect.RequiredCount);
        Assert.Equal(80, gather.Rewards.XP);
    }

    [Fact]
    public void ShippedQuestsHaveLocalizedTitlesAndDescriptions()
    {
        IReadOnlyDictionary<string, QuestDefinition> quests = QuestLoader.LoadQuests();
        string localizationDirectory = Path.Combine(AppContext.BaseDirectory, "Data", "Localization");

        AssertShippedQuestKeysAreLocalized(quests, localizationDirectory, "en");
        AssertShippedQuestKeysAreLocalized(quests, localizationDirectory, "pl");
    }

    [Fact]
    public void LookupIsCaseInsensitive()
    {
        IReadOnlyDictionary<string, QuestDefinition> quests = QuestLoader.LoadQuests();

        Assert.True(quests.TryGetValue("hUnTtHeDiReWoLvEs", out QuestDefinition? quest));
        Assert.Equal("HuntTheDireWolves", quest.Id);
    }

    [Fact]
    public void LoadRejectsBlankDirectory()
    {
        Assert.Throws<ArgumentException>(() => QuestLoader.LoadQuests(" "));
    }

    [Fact]
    public void MissingFileReturnsAnEmptyBookAndWarns()
    {
        List<string> warnings = new();

        IReadOnlyDictionary<string, QuestDefinition> quests = QuestLoader.LoadQuests(_directory, warnings.Add);

        Assert.Empty(quests);
        Assert.Single(warnings);
    }

    [Fact]
    public void InvalidJsonReturnsAnEmptyBookAndWarns()
    {
        WriteQuestsFile("{ not json }");
        List<string> warnings = new();

        IReadOnlyDictionary<string, QuestDefinition> quests = QuestLoader.LoadQuests(_directory, warnings.Add);

        Assert.Empty(quests);
        Assert.Single(warnings);
    }

    [Fact]
    public void MissingQuestsArrayReturnsAnEmptyBookAndWarns()
    {
        WriteQuestsFile("""{ "other": [] }""");
        List<string> warnings = new();

        IReadOnlyDictionary<string, QuestDefinition> quests = QuestLoader.LoadQuests(_directory, warnings.Add);

        Assert.Empty(quests);
        Assert.Single(warnings);
    }

    [Fact]
    public void ValidQuestIsLoadedWithEveryObjectiveAndReward()
    {
        WriteQuestsFile("""
            {
              "quests": [
                {
                  "id": " Mixed ",
                  "titleKey": "quest.mixed.title",
                  "descriptionKey": "quest.mixed.description",
                  "objectives": [
                    { "type": "KillArchetype", "targetId": "Monster", "requiredCount": 2 },
                    { "type": "CollectItem", "targetId": "GhoulEssence", "requiredCount": 3 }
                  ],
                  "rewards": {
                    "xp": 250,
                    "itemIds": [" Lantern ", "HealingDraught"]
                  }
                }
              ]
            }
            """);

        IReadOnlyDictionary<string, QuestDefinition> quests = QuestLoader.LoadQuests(_directory);

        QuestDefinition quest = Assert.Single(quests.Values);
        Assert.Equal("Mixed", quest.Id);
        Assert.Equal("quest.mixed.title", quest.TitleKey);
        Assert.Equal("quest.mixed.description", quest.DescriptionKey);
        Assert.Equal(2, quest.Objectives.Count);
        Assert.Equal(QuestObjectiveType.KillArchetype, quest.Objectives[0].Type);
        Assert.Equal("Monster", quest.Objectives[0].TargetId);
        Assert.Equal(2, quest.Objectives[0].RequiredCount);
        Assert.Equal(QuestObjectiveType.CollectItem, quest.Objectives[1].Type);
        Assert.Equal("GhoulEssence", quest.Objectives[1].TargetId);
        Assert.Equal(3, quest.Objectives[1].RequiredCount);
        Assert.Equal(250, quest.Rewards.XP);
        Assert.Equal(2, quest.Rewards.ItemIds.Count);
        Assert.Equal("Lantern", quest.Rewards.ItemIds[0]);
        Assert.Equal("HealingDraught", quest.Rewards.ItemIds[1]);
    }

    [Fact]
    public void QuestWithoutRewardsDefaultsToNoReward()
    {
        WriteQuestsFile(ValidQuestJson(id: "NoReward", rewards: string.Empty));

        QuestDefinition quest = Assert.Single(QuestLoader.LoadQuests(_directory).Values);

        Assert.Equal(0, quest.Rewards.XP);
        Assert.Empty(quest.Rewards.ItemIds);
    }

    [Fact]
    public void InvalidEntriesAreSkippedWithAWarning()
    {
        WriteQuestsFile("""
            {
              "quests": [
                null,
                { "titleKey": "a", "descriptionKey": "b", "objectives": [ { "type": "KillArchetype", "targetId": "Beast", "requiredCount": 1 } ] },
                { "id": "NoTitle", "descriptionKey": "b", "objectives": [ { "type": "KillArchetype", "targetId": "Beast", "requiredCount": 1 } ] },
                { "id": "NoDescription", "titleKey": "a", "objectives": [ { "type": "KillArchetype", "targetId": "Beast", "requiredCount": 1 } ] },
                { "id": "NoObjectives", "titleKey": "a", "descriptionKey": "b" },
                { "id": "BadType", "titleKey": "a", "descriptionKey": "b", "objectives": [ { "type": "Escort", "targetId": "Beast", "requiredCount": 1 } ] },
                { "id": "NoTarget", "titleKey": "a", "descriptionKey": "b", "objectives": [ { "type": "KillArchetype", "requiredCount": 1 } ] },
                { "id": "ZeroCount", "titleKey": "a", "descriptionKey": "b", "objectives": [ { "type": "KillArchetype", "targetId": "Beast", "requiredCount": 0 } ] },
                { "id": "NullObjective", "titleKey": "a", "descriptionKey": "b", "objectives": [ null ] },
                { "id": "NegativeXp", "titleKey": "a", "descriptionKey": "b", "objectives": [ { "type": "KillArchetype", "targetId": "Beast", "requiredCount": 1 } ], "rewards": { "xp": -5 } }
              ]
            }
            """);
        List<string> warnings = new();

        IReadOnlyDictionary<string, QuestDefinition> quests = QuestLoader.LoadQuests(_directory, warnings.Add);

        Assert.Empty(quests);
        Assert.Equal(10, warnings.Count);
    }

    [Fact]
    public void BlankRewardItemsAreIgnoredWithAWarning()
    {
        WriteQuestsFile("""
            {
              "quests": [
                {
                  "id": "BlankItem",
                  "titleKey": "a",
                  "descriptionKey": "b",
                  "objectives": [ { "type": "CollectItem", "targetId": "BeastHide", "requiredCount": 1 } ],
                  "rewards": { "xp": 10, "itemIds": ["", " ", "BeastHide"] }
                }
              ]
            }
            """);
        List<string> warnings = new();

        QuestDefinition quest = Assert.Single(QuestLoader.LoadQuests(_directory, warnings.Add).Values);

        Assert.Equal("BeastHide", Assert.Single(quest.Rewards.ItemIds));
        Assert.Equal(2, warnings.Count);
    }

    [Fact]
    public void DuplicateQuestIdsKeepTheFirstDefinition()
    {
        WriteQuestsFile("""
            {
              "quests": [
                { "id": "Same", "titleKey": "first", "descriptionKey": "b", "objectives": [ { "type": "KillArchetype", "targetId": "Beast", "requiredCount": 1 } ] },
                { "id": "same", "titleKey": "second", "descriptionKey": "b", "objectives": [ { "type": "KillArchetype", "targetId": "Beast", "requiredCount": 1 } ] }
              ]
            }
            """);
        List<string> warnings = new();

        IReadOnlyDictionary<string, QuestDefinition> quests = QuestLoader.LoadQuests(_directory, warnings.Add);

        Assert.Single(quests);
        Assert.Equal("first", quests["Same"].TitleKey);
        Assert.Single(warnings);
    }

    private static void AssertShippedQuestKeysAreLocalized(
        IReadOnlyDictionary<string, QuestDefinition> quests,
        string localizationDirectory,
        string language)
    {
        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(Path.Combine(localizationDirectory, language + ".json")));

        foreach (QuestDefinition quest in quests.Values)
        {
            Assert.True(document.RootElement.TryGetProperty(quest.TitleKey, out _), $"Missing localization key '{quest.TitleKey}' in {language}.json.");
            Assert.True(document.RootElement.TryGetProperty(quest.DescriptionKey, out _), $"Missing localization key '{quest.DescriptionKey}' in {language}.json.");
            Assert.False(string.IsNullOrWhiteSpace(quest.IntroDialogueKey), $"Quest '{quest.Id}' is missing an intro dialogue key.");
            Assert.False(string.IsNullOrWhiteSpace(quest.InProgressDialogueKey), $"Quest '{quest.Id}' is missing an in-progress dialogue key.");
            Assert.False(string.IsNullOrWhiteSpace(quest.TurnInDialogueKey), $"Quest '{quest.Id}' is missing a turn-in dialogue key.");
            Assert.False(string.IsNullOrWhiteSpace(quest.IdleChatterKey), $"Quest '{quest.Id}' is missing an idle chatter key.");
            Assert.True(document.RootElement.TryGetProperty(quest.IntroDialogueKey, out _), $"Missing localization key '{quest.IntroDialogueKey}' in {language}.json.");
            Assert.True(document.RootElement.TryGetProperty(quest.InProgressDialogueKey, out _), $"Missing localization key '{quest.InProgressDialogueKey}' in {language}.json.");
            Assert.True(document.RootElement.TryGetProperty(quest.TurnInDialogueKey, out _), $"Missing localization key '{quest.TurnInDialogueKey}' in {language}.json.");
            Assert.True(document.RootElement.TryGetProperty(quest.IdleChatterKey, out _), $"Missing localization key '{quest.IdleChatterKey}' in {language}.json.");
        }
    }

    private static string ValidQuestJson(string id, string rewards)
    {
        return $$"""
            {
              "quests": [
                {
                  "id": "{{id}}",
                  "titleKey": "quest.{{id}}.title",
                  "descriptionKey": "quest.{{id}}.description",
                  "objectives": [ { "type": "KillArchetype", "targetId": "Beast", "requiredCount": 1 } ]
                  {{(string.IsNullOrEmpty(rewards) ? string.Empty : "," + rewards)}}
                }
              ]
            }
            """;
    }

    private void WriteQuestsFile(string json)
    {
        File.WriteAllText(Path.Combine(_directory, QuestLoader.QuestsFileName), json);
    }
}
