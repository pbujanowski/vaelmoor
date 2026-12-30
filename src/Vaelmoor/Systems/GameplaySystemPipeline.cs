using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

using Vaelmoor.Components;
using Vaelmoor.Services;
using Vaelmoor.UI;

namespace Vaelmoor.Systems;

/// <summary>Systems the gameplay composition creates itself and hands back to the caller.</summary>
public sealed class GameplayPipelineResult
{
    public GameplayPipelineResult(
        ActionStateSystem actionStates,
        FloatingTextSystem floatingText,
        EntityCleanupSystem cleanup,
        InteractionSystem interaction,
        HitstopTimer? hitstopTimer = null)
    {
        ActionStates = actionStates;
        FloatingText = floatingText;
        Cleanup = cleanup;
        Interaction = interaction;
        HitstopTimer = hitstopTimer ?? new HitstopTimer();
    }

    /// <summary>The shared action state machine that AI and player input feed.</summary>
    public ActionStateSystem ActionStates { get; }

    /// <summary>NPC dialogue and quest interaction system (T14.3).</summary>
    public InteractionSystem Interaction { get; }

    /// <summary>Lightweight freeze-frame timer updated by the pipeline (T16.1).</summary>
    public HitstopTimer HitstopTimer { get; }

    /// <summary>Floating combat text system; headless when no graphics device is supplied.</summary>
    public FloatingTextSystem FloatingText { get; }

    /// <summary>Last system in the pipeline; destroys dead entities at the end of the frame.</summary>
    public EntityCleanupSystem Cleanup { get; }
}

/// <summary>
/// Registers every gameplay <see cref="ISystem"/> on a <see cref="World"/> in the deterministic AGENTS.md order:
/// Input (polled in Update) -> AI -> Boss -> Stealth -> Hallucination -> ActionState -> Movement -> Collision ->
/// WorldProp -> Combat -> Defense -> Projectiles -> Loot -> Progression -> RunTelemetry -> Campfire -> Interaction ->
/// ZoneTransition -> PlayerDeath -> Animation -> FloatingText -> Cleanup.
/// The same method is used by <see cref="VaelmoorGame"/> and by the headless architecture tests.
/// </summary>
public static class GameplaySystemPipeline
{
    /// <summary>Shared freeze-frame timer updated by the pipeline (T16.1).</summary>
    public static HitstopTimer HitstopTimer { get; private set; } = new();
    public static GameplayPipelineResult Register(
        World world,
        InputService input,
        Camera2D camera,
        IReadOnlyDictionary<string, ItemDefinition>? items,
        IReadOnlyDictionary<string, EnemyDefinition> enemies,
        IReadOnlyDictionary<string, DropTableDefinition> dropTables,
        SkillCatalog skills,
        BestiaryService bestiary,
        QuestService quests,
        ProgressionSystem progression,
        WorldPropSystem worldProps,
        LootSystem loot,
        RunTelemetry telemetry,
        CampfireSystem campfire,
        ZoneTransitionService zoneTransitions,
        PlayerDeathSystem death,
        GraphicsDevice? graphicsDevice = null,
        LocalizationService? localization = null,
        TrialOfAshService? trialOfAsh = null,
        ZoneSetPieceService? setPieces = null,
        AssistRuntime? assist = null,
        ShrineService? shrines = null,
        CampTrainingService? campTraining = null)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(camera);
        ArgumentNullException.ThrowIfNull(enemies);
        ArgumentNullException.ThrowIfNull(dropTables);
        ArgumentNullException.ThrowIfNull(skills);
        ArgumentNullException.ThrowIfNull(bestiary);
        ArgumentNullException.ThrowIfNull(quests);
        ArgumentNullException.ThrowIfNull(progression);
        ArgumentNullException.ThrowIfNull(worldProps);
        ArgumentNullException.ThrowIfNull(loot);
        ArgumentNullException.ThrowIfNull(telemetry);
        ArgumentNullException.ThrowIfNull(campfire);
        ArgumentNullException.ThrowIfNull(zoneTransitions);
        ArgumentNullException.ThrowIfNull(death);

        EntityManager entities = world.Entities;
        EventBus events = world.Events;

        HitstopTimer hitstopTimer = new();
        HitstopTimer = hitstopTimer;

        events.Subscribe<ParrySuccessEvent>(evt =>
        {
            hitstopTimer.Trigger(0.055f);
            camera.AddDirectionalImpulse(Vector2.UnitX, 4f);
        });
        events.Subscribe<GuardBreakEvent>(evt =>
        {
            hitstopTimer.Trigger(0.035f);
            camera.AddDirectionalImpulse(evt.Position == Vector2.Zero ? Vector2.UnitX : Vector2.Normalize(evt.Position), 4f);
        });
        events.Subscribe<DamageDealtEvent>(evt =>
        {
            if (evt.IsCrit && entities.GetPool<PlayerTagComponent>().Contains(evt.SourceId))
            {
                hitstopTimer.Trigger(0.035f);
                camera.AddDirectionalImpulse(evt.HitDirection == Vector2.Zero ? Vector2.UnitX : evt.HitDirection, 4f);
            }
        });

        ActionStateSystem actionStates = new(entities, input, events, items: items);
        DialogueOverlay dialogue = new();
        AISystem aiSystem = new(entities) { Assist = assist };
        world.AddSystem(aiSystem);
        world.AddSystem(new NpcRoutineSystem(entities, dialogue));
        world.AddSystem(new BossSystem(entities, events) { Assist = assist });
        world.AddSystem(new StealthSystem(entities, input, items, events, bestiary: bestiary) { Assist = assist });
        world.AddSystem(new PlayerAbilitySystem(entities, input, items, events, worldProps));
        world.AddSystem(new DreadHallucinationSystem(entities, events));
        world.AddSystem(actionStates);
        world.AddSystem(new MovementSystem(entities, input));
        world.AddSystem(new CollisionSystem(entities));
        world.AddSystem(worldProps);

        if (setPieces is not null)
        {
            world.AddSystem(setPieces);
        }

        world.AddSystem(new MeleeCombatSystem(entities, events, camera, items, bestiary: bestiary) { Assist = assist });
        world.AddSystem(new DefenseSystem(entities, events, input));
        world.AddSystem(new ProjectileSystem(entities, events, items, camera, bestiary: bestiary) { Assist = assist });
        world.AddSystem(loot);
        world.AddSystem(progression);
        world.AddSystem(telemetry);
        world.AddSystem(campfire);
        InteractionSystem interaction = new(entities, events, input, quests, progression, items, dialogue, trialOfAsh, shrines, campTraining);
        world.AddSystem(interaction);
        world.AddSystem(new ZoneTransitionSystem(entities, zoneTransitions, input, camera, events, quests));
        world.AddSystem(death);
        world.AddSystem(new AnimationSystem(entities, events));
        FloatingTextSystem floatingText = graphicsDevice is null
            ? new FloatingTextSystem(entities, events, localization: localization)
            : new FloatingTextSystem(entities, events, camera, graphicsDevice, localization);
        world.AddSystem(floatingText);
        EntityCleanupSystem cleanup = new(entities, events);
        world.AddSystem(cleanup);

        return new GameplayPipelineResult(actionStates, floatingText, cleanup, interaction, hitstopTimer);
    }
}
