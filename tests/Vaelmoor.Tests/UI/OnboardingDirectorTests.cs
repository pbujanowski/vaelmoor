using Microsoft.Xna.Framework;

using Vaelmoor;
using Vaelmoor.Models;
using Vaelmoor.Services;
using Vaelmoor.UI;

using Xunit;

namespace Vaelmoor.Tests.UI;

public sealed class OnboardingDirectorTests
{
    [Fact]
    public void CampArrivalWaitsForNpcInteractionAndHidesInDarkZones()
    {
        using OnboardingDirector director = CreateDirector();

        Assert.Equal(OnboardingStep.CampArrival, director.Step);
        Assert.True(director.IsPromptVisible);

        director.Update(0.016f, isMoving: true, lanternPressed: true, attackPressed: true, blockHeld: true, footworkPressed: true, inventoryPressed: true, isZoneSafe: true, campfireInRange: false);
        Assert.Equal(OnboardingStep.CampArrival, director.Step);

        director.NotifyNpcInteracted();
        Assert.Equal(OnboardingStep.DarknessLantern, director.Step);
        Assert.False(director.IsPromptVisible);

        director.Update(0.016f, isMoving: false, lanternPressed: false, attackPressed: false, blockHeld: false, footworkPressed: false, inventoryPressed: false, isZoneSafe: false, campfireInRange: false);
        Assert.True(director.IsPromptVisible);
    }

    [Fact]
    public void LeavingCampAdvancesTheCampHint()
    {
        using OnboardingDirector director = CreateDirector();

        director.Update(0.016f, isMoving: false, lanternPressed: false, attackPressed: false, blockHeld: false, footworkPressed: false, inventoryPressed: false, isZoneSafe: false, campfireInRange: false);

        Assert.Equal(OnboardingStep.DarknessLantern, director.Step);
        Assert.True(director.IsPromptVisible);
    }

    [Fact]
    public void DarknessLanternCompletesOnlyAfterMovementAndLanternInDarkZone()
    {
        using OnboardingDirector director = CreateDirector(initialStep: (int)OnboardingStep.DarknessLantern);

        director.Update(0.016f, isMoving: true, lanternPressed: true, attackPressed: false, blockHeld: false, footworkPressed: false, inventoryPressed: false, isZoneSafe: true, campfireInRange: false);
        Assert.Equal(OnboardingStep.DarknessLantern, director.Step);

        director.Update(0.016f, isMoving: true, lanternPressed: false, attackPressed: false, blockHeld: false, footworkPressed: false, inventoryPressed: false, isZoneSafe: false, campfireInRange: false);
        Assert.Equal(OnboardingStep.DarknessLantern, director.Step);

        director.Update(0.016f, isMoving: false, lanternPressed: true, attackPressed: false, blockHeld: false, footworkPressed: false, inventoryPressed: false, isZoneSafe: false, campfireInRange: false);
        Assert.Equal(OnboardingStep.CombatBasics, director.Step);

        using OnboardingDirector lanternOnly = CreateDirector(initialStep: (int)OnboardingStep.DarknessLantern);
        lanternOnly.Update(0.016f, isMoving: false, lanternPressed: true, attackPressed: false, blockHeld: false, footworkPressed: false, inventoryPressed: false, isZoneSafe: false, campfireInRange: false);
        Assert.Equal(OnboardingStep.DarknessLantern, lanternOnly.Step);

        using OnboardingDirector moveOnly = CreateDirector(initialStep: (int)OnboardingStep.DarknessLantern);
        moveOnly.Update(0.016f, isMoving: true, lanternPressed: false, attackPressed: false, blockHeld: false, footworkPressed: false, inventoryPressed: false, isZoneSafe: false, campfireInRange: false);
        Assert.Equal(OnboardingStep.DarknessLantern, moveOnly.Step);
    }

    [Fact]
    public void CombatHintWaitsForAnEnemyTelegraphAndCompletesOnAttackOrGuardOrParry()
    {
        using OnboardingDirector attackDirector = CreateDirector(initialStep: (int)OnboardingStep.CombatBasics);

        Assert.False(attackDirector.IsPromptVisible);
        attackDirector.Update(0.016f, isMoving: false, lanternPressed: true, attackPressed: true, blockHeld: false, footworkPressed: false, inventoryPressed: false, isZoneSafe: false, campfireInRange: false);
        Assert.Equal(OnboardingStep.CombatBasics, attackDirector.Step);

        attackDirector.NotifyEnemyTelegraph();
        Assert.True(attackDirector.IsPromptVisible);
        attackDirector.NotifyParry();
        Assert.Equal(OnboardingStep.Footwork, attackDirector.Step);

        using OnboardingDirector blockDirector = CreateDirector(initialStep: (int)OnboardingStep.CombatBasics);
        blockDirector.NotifyEnemyTelegraph();
        blockDirector.Update(0.016f, isMoving: false, lanternPressed: false, attackPressed: false, blockHeld: true, footworkPressed: false, inventoryPressed: false, isZoneSafe: false, campfireInRange: false);
        Assert.Equal(OnboardingStep.Footwork, blockDirector.Step);

        using OnboardingDirector attackPressDirector = CreateDirector(initialStep: (int)OnboardingStep.CombatBasics);
        attackPressDirector.NotifyEnemyTelegraph();
        attackPressDirector.Update(0.016f, isMoving: false, lanternPressed: false, attackPressed: true, blockHeld: false, footworkPressed: false, inventoryPressed: false, isZoneSafe: false, campfireInRange: false);
        Assert.Equal(OnboardingStep.Footwork, attackPressDirector.Step);
    }

    [Fact]
    public void FootworkInventoryAndCampfireAdvanceOnTheirMatchingActions()
    {
        using OnboardingDirector director = CreateDirector(initialStep: (int)OnboardingStep.Footwork);

        director.Update(0.016f, isMoving: false, lanternPressed: false, attackPressed: false, blockHeld: false, footworkPressed: true, inventoryPressed: false, isZoneSafe: false, campfireInRange: false);
        Assert.Equal(OnboardingStep.Inventory, director.Step);

        director.Update(0.016f, isMoving: false, lanternPressed: false, attackPressed: false, blockHeld: false, footworkPressed: false, inventoryPressed: true, isZoneSafe: false, campfireInRange: false);
        Assert.Equal(OnboardingStep.CampfireFuel, director.Step);

        Assert.False(director.IsPromptVisible);
        director.Update(0.016f, isMoving: false, lanternPressed: false, attackPressed: false, blockHeld: false, footworkPressed: false, inventoryPressed: false, isZoneSafe: true, campfireInRange: true);
        Assert.True(director.IsPromptVisible);

        director.NotifyCampfireRested();
        Assert.Equal(OnboardingStep.Complete, director.Step);
        Assert.True(director.IsComplete);
        Assert.False(director.IsPromptVisible);
        Assert.Equal(string.Empty, director.Title);
    }

    [Fact]
    public void DisabledHintsDoNotShowOrAdvance()
    {
        using OnboardingDirector director = CreateDirector();
        director.SetHintsEnabled(false);

        Assert.False(director.IsPromptVisible);
        director.NotifyNpcInteracted();
        director.Update(0.016f, isMoving: true, lanternPressed: true, attackPressed: true, blockHeld: true, footworkPressed: true, inventoryPressed: true, isZoneSafe: false, campfireInRange: true);

        Assert.Equal(OnboardingStep.CampArrival, director.Step);

        director.SetHintsEnabled(true);
        Assert.True(director.IsPromptVisible);
    }

    [Fact]
    public void SuppressedHintsHideAndHoldTheStep()
    {
        using OnboardingDirector director = CreateDirector();
        director.SetSuppressed(true);

        Assert.False(director.IsPromptVisible);
        director.NotifyNpcInteracted();
        Assert.Equal(OnboardingStep.CampArrival, director.Step);

        director.SetSuppressed(false);
        director.NotifyNpcInteracted();
        Assert.Equal(OnboardingStep.DarknessLantern, director.Step);
    }

    [Fact]
    public void PlayerNameIsFormattedIntoTheCampHint()
    {
        using OnboardingDirector director = CreateDirector();
        director.SetPlayerProfile("Ala", CharacterGender.Female);

        Assert.Contains("Ala", string.Join(" ", director.BodyLines.ToArray()), StringComparison.Ordinal);
    }

    [Fact]
    public void UpdateAndLookupAllocateNothingInSteadyState()
    {
        using OnboardingDirector director = CreateDirector(initialStep: (int)OnboardingStep.DarknessLantern);
        director.SetPlayerProfile("Ala", CharacterGender.Male);
        director.Update(0.016f, isMoving: true, lanternPressed: false, attackPressed: false, blockHeld: false, footworkPressed: false, inventoryPressed: false, isZoneSafe: false, campfireInRange: false);

        long before = GC.GetAllocatedBytesForCurrentThread();

        for (int i = 0; i < 200; i++)
        {
            director.Update(0.016f, isMoving: true, lanternPressed: false, attackPressed: false, blockHeld: false, footworkPressed: false, inventoryPressed: false, isZoneSafe: false, campfireInRange: false);
            bool visible = director.IsPromptVisible;
            int titleLength = director.Title.Length;
            ReadOnlySpan<string> lines = director.BodyLines;
            int lineCount = lines.Length;

            for (int line = 0; line < lineCount; line++)
            {
                titleLength += lines[line].Length;
            }

            if (!visible || titleLength <= 0)
            {
                Assert.Fail("The hint prompt lost its content.");
            }
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, allocated);
    }

    [Fact]
    public void HintPanelStaysInside16By9And16By10Viewports()
    {
        Point wide = HudRenderer.GetVirtualViewportSize(1920, 1080);
        Point steamDeck = HudRenderer.GetVirtualViewportSize(1280, 800);

        foreach (Point viewport in new[] { wide, steamDeck })
        {
            Rectangle panel = HudRenderer.AnchorBottomCenter(viewport.X, viewport.Y, 900, 140, HudRenderer.Margin);

            Assert.True(panel.Left >= 0);
            Assert.True(panel.Top >= 0);
            Assert.True(panel.Right <= viewport.X);
            Assert.True(panel.Bottom <= viewport.Y);
            Assert.Equal((viewport.X - panel.Width) / 2, panel.X);

            Rectangle oversized = HudRenderer.AnchorBottomCenter(viewport.X, viewport.Y, 5000, 5000, HudRenderer.Margin);
            Assert.True(oversized.Left >= 0 && oversized.Top >= 0);
            Assert.True(oversized.Right <= viewport.X && oversized.Bottom <= viewport.Y);
        }

        Assert.Equal(new Rectangle((1920 - 900) / 2, 1080 - 24 - 140, 900, 140), HudRenderer.AnchorBottomCenter(1920, 1080, 900, 140, 24));
    }

    [Theory]
    [InlineData("en")]
    [InlineData("pl")]
    public void OnboardingKeysExistInTheShippedLocalization(string language)
    {
        LocalizationService localization = LocalizationService.Load(
            Path.Combine(AppContext.BaseDirectory, "Data", "Localization"),
            language,
            _ => { });
        using OnboardingDirector director = new(localization);
        director.SetPlayerProfile("Patryk", CharacterGender.Male);

        for (int step = 0; step < OnboardingDirector.ActiveStepCount; step++)
        {
            director.SetStep(step);
            Assert.NotEmpty(director.Title);
            Assert.NotEqual($"onboarding.step{step}", director.Title);
            Assert.True(director.BodyLines.Length > 0);
            Assert.All(director.BodyLines.ToArray(), line => Assert.False(string.IsNullOrWhiteSpace(line)));
        }

        Assert.NotEqual("settings.tutorialHints", localization.Get("settings.tutorialHints"));
    }

    [Fact]
    public void TutorialHintsSettingDefaultsOnAndPersistsThroughSettingsService()
    {
        string path = Path.Combine(Path.GetTempPath(), "vaelmoor-hints-" + Guid.NewGuid().ToString("N"), "settings.json");

        try
        {
            Assert.True(new GameSettings().ShowTutorialHints);
            SettingsService service = SettingsService.Load(path);
            Assert.True(service.Settings.ShowTutorialHints);

            service.SetShowTutorialHints(false);

            Assert.False(service.Settings.ShowTutorialHints);
            Assert.False(GameSettings.Load(path).ShowTutorialHints);
        }
        finally
        {
            string? directory = Path.GetDirectoryName(path);

            if (directory is not null && Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    private static OnboardingDirector CreateDirector(int initialStep = 0, bool introSeen = true, DialogueOverlay? dialogue = null)
    {
        LocalizationService localization = new(new Dictionary<string, string>
        {
            ["onboarding.campArrival.title"] = "Vaelmoor Camp",
            ["onboarding.campArrival.body"] = "{playerName}, speak with the Warden, the Quartermaster and MossWitch.",
            ["onboarding.darknessLantern.title"] = "The Dark Beyond",
            ["onboarding.darknessLantern.body"] = "Move with WASD and press F to raise your lantern.",
            ["onboarding.combat.title"] = "Steel Answers",
            ["onboarding.combat.body"] = "Press J to attack or hold K to guard.",
            ["onboarding.footwork.title"] = "Footwork",
            ["onboarding.footwork.body"] = "Press Space to backstep.",
            ["onboarding.inventory.title"] = "Pack and Blade",
            ["onboarding.inventory.body"] = "Press Tab to open your inventory.",
            ["onboarding.campfire.title"] = "Campfire Rest",
            ["onboarding.campfire.body"] = "Rest at the campfire. Press F to save lantern oil.",
            ["intro.waking.speaker"] = "The Embers",
            ["intro.waking.body"] = "{playerName}, the fire is nearly ash. Rest with E or speak with the Warden.",
            ["intro.lantern.speaker"] = "The Cold Lantern",
            ["intro.lantern.body"] = "Press F to light or snuff the lantern. Light pushes Dread back.",
            ["intro.swamp.speaker"] = "The Palisade",
            ["intro.swamp.body"] = "AshSwamp begins past the palisade. Keep your lantern fed.",
            ["intro.whisper.speaker"] = "The Whisper",
            ["intro.whisper.body"] = "When the lantern gutters, something in the mire speaks your name.",
            ["intro.hint"] = "E: continue   Esc: skip the waking",
        });

        return new OnboardingDirector(localization, initialStep, introSeen, dialogue);
    }

    [Fact]
    public void OpeningBeatsPlayInOrderThenCompleteAndUnlockInput()
    {
        DialogueOverlay dialogue = new();
        using OnboardingDirector director = CreateDirector(introSeen: false, dialogue: dialogue);

        Assert.True(director.IsIntroActive);
        Assert.True(director.IsInputLocked);
        Assert.False(director.IsPromptVisible);
        Assert.True(dialogue.IsVisible);
        Assert.Equal(DialogueKind.Opening, dialogue.Kind);
        Assert.Equal(OnboardingDirector.IntroSpeakerId, dialogue.NpcId);
        Assert.Equal(OnboardingDirector.IntroHintKey, dialogue.PromptKey);

        director.UpdateIntro(advancePressed: false, skipPressed: false);
        Assert.Equal(IntroBeat.WakingAtCamp, director.IntroBeat);
        Assert.Equal("intro.waking.body", dialogue.TextKey);

        director.UpdateIntro(advancePressed: true, skipPressed: false);
        Assert.Equal(IntroBeat.LanternAndDread, director.IntroBeat);
        Assert.Equal("intro.lantern.body", dialogue.TextKey);
        Assert.True(dialogue.IsVisible);

        director.UpdateIntro(advancePressed: true, skipPressed: false);
        Assert.Equal(IntroBeat.IntoAshSwamp, director.IntroBeat);
        Assert.Equal("intro.swamp.body", dialogue.TextKey);

        director.UpdateIntro(advancePressed: true, skipPressed: false);
        Assert.Equal(IntroBeat.FirstWhisper, director.IntroBeat);
        Assert.Equal("intro.whisper.body", dialogue.TextKey);
        Assert.True(director.IsInputLocked);

        director.UpdateIntro(advancePressed: true, skipPressed: false);

        Assert.Equal(IntroBeat.Complete, director.IntroBeat);
        Assert.True(director.IntroSeen);
        Assert.False(director.IsIntroActive);
        Assert.False(director.IsInputLocked);
        Assert.False(dialogue.IsVisible);
    }

    [Fact]
    public void SkippingTheOpeningHidesTheBeatMarksItSeenAndReleasesInputLock()
    {
        DialogueOverlay dialogue = new();
        using OnboardingDirector director = CreateDirector(introSeen: false, dialogue: dialogue);
        director.UpdateIntro(advancePressed: true, skipPressed: false);
        Assert.Equal(IntroBeat.LanternAndDread, director.IntroBeat);

        director.UpdateIntro(advancePressed: false, skipPressed: true);

        Assert.True(director.IntroSeen);
        Assert.Equal(IntroBeat.Complete, director.IntroBeat);
        Assert.False(director.IsIntroActive);
        Assert.False(director.IsInputLocked);
        Assert.False(dialogue.IsVisible);
        Assert.False(director.SkipIntro());

        director.UpdateIntro(advancePressed: true, skipPressed: false);
        Assert.Equal(IntroBeat.Complete, director.IntroBeat);
        Assert.False(dialogue.IsVisible);

        // The tutorial hint panel is available again once the opening lock is gone.
        Assert.True(director.IsPromptVisible);
    }

    [Fact]
    public void OpeningHoldsTutorialHintsUntilItEnds()
    {
        DialogueOverlay dialogue = new();
        using OnboardingDirector director = CreateDirector(introSeen: false, dialogue: dialogue);

        director.Update(0.016f, isMoving: true, lanternPressed: true, attackPressed: true, blockHeld: true, footworkPressed: true, inventoryPressed: true, isZoneSafe: false, campfireInRange: true);
        director.NotifyNpcInteracted();

        Assert.Equal(OnboardingStep.CampArrival, director.Step);
        Assert.False(director.IsPromptVisible);

        director.UpdateIntro(advancePressed: false, skipPressed: true);
        director.NotifyNpcInteracted();

        Assert.Equal(OnboardingStep.DarknessLantern, director.Step);
    }

    [Fact]
    public void LoadedSaveWithIntroSeenDoesNotReplayTheOpening()
    {
        DialogueOverlay dialogue = new();
        using OnboardingDirector seen = CreateDirector(dialogue: dialogue);
        seen.SetIntroSeen(true);

        Assert.True(seen.IntroSeen);
        Assert.False(seen.IsIntroActive);
        Assert.False(seen.IsInputLocked);
        Assert.False(dialogue.IsVisible);
        seen.UpdateIntro(advancePressed: true, skipPressed: true);
        Assert.False(dialogue.IsVisible);

        // A fresh run starts the opening, and restoring the seen flag still cuts an active beat short.
        seen.SetIntroSeen(false);
        Assert.True(seen.IsIntroActive);
        Assert.True(dialogue.IsVisible);
        Assert.Equal("intro.waking.body", dialogue.TextKey);

        seen.SetIntroSeen(true);
        Assert.False(seen.IsIntroActive);
        Assert.False(seen.IsInputLocked);
        Assert.False(dialogue.IsVisible);
    }

    [Fact]
    public void IntroSeenPersistsThroughSaveServiceAndClearsForNewGame()
    {
        string directory = Path.Combine(Path.GetTempPath(), "vaelmoor-intro-" + Guid.NewGuid().ToString("N"));
        EntityManager entities = new();
        EventBus events = new();
        QuestService quests = new(entities, events, new Dictionary<string, QuestDefinition>(), new Dictionary<string, EnemyDefinition>());
        InventoryService inventory = new(entities, new Dictionary<string, ItemDefinition>());
        SaveService service = new(entities, quests, inventory, directory);

        try
        {
            service.OnboardingStep = 2;
            service.IntroSeen = true;
            SaveData written = new() { ClassId = "Vanguard", OnboardingStep = service.OnboardingStep, IntroSeen = service.IntroSeen };
            Assert.True(service.Save(written));

            SaveData loaded = Assert.IsType<SaveData>(service.Load());
            Assert.True(loaded.IntroSeen);

            DialogueOverlay dialogue = new();
            using OnboardingDirector restored = CreateDirector(initialStep: loaded.OnboardingStep, introSeen: loaded.IntroSeen, dialogue: dialogue);
            Assert.False(restored.IsIntroActive);
            Assert.False(dialogue.IsVisible);

            service.ResetOnboarding();
            Assert.False(service.IntroSeen);
            Assert.Equal(0, service.OnboardingStep);
        }
        finally
        {
            service.Dispose();
            quests.Dispose();

            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Theory]
    [InlineData("en")]
    [InlineData("pl")]
    public void OpeningKeysExistInTheShippedLocalization(string language)
    {
        LocalizationService localization = LocalizationService.Load(
            Path.Combine(AppContext.BaseDirectory, "Data", "Localization"),
            language,
            _ => { });
        DialogueOverlay dialogue = new();
        using OnboardingDirector director = new(localization, introSeen: false, dialogue: dialogue);
        director.SetPlayerProfile("Patryk", CharacterGender.Male);

        for (int beat = 0; beat < OnboardingDirector.IntroBeatCount; beat++)
        {
            Assert.True(dialogue.IsVisible);
            Assert.Equal(DialogueKind.Opening, dialogue.Kind);
            string speaker = localization.Get(dialogue.NpcNameKey);
            Assert.False(string.IsNullOrWhiteSpace(speaker));
            Assert.NotEqual(dialogue.NpcNameKey, speaker);
            string body = localization.FormatForPlayer(dialogue.TextKey, "Patryk", CharacterGender.Male);
            Assert.False(string.IsNullOrWhiteSpace(body));
            Assert.NotEqual(dialogue.TextKey, body);

            if (beat == 0)
            {
                Assert.Contains("Patryk", body, StringComparison.Ordinal);
            }

            string hint = localization.Get(dialogue.PromptKey);
            Assert.False(string.IsNullOrWhiteSpace(hint));
            Assert.NotEqual(dialogue.PromptKey, hint);

            director.UpdateIntro(advancePressed: true, skipPressed: false);
        }

        Assert.False(dialogue.IsVisible);
        Assert.True(director.IntroSeen);
    }
}
