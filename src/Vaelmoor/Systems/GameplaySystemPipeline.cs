using Microsoft.Xna.Framework.Graphics;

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
        InteractionSystem interaction)
    {
        ActionStates = actionStates;
        FloatingText = floatingText;
        Cleanup = cleanup;
        Interaction = interaction;
    }

    /// <summary>The shared action state machine that AI and player input feed.</summary>
    public ActionStateSystem ActionStates { get; }

    /// <summary>NPC dialogue and quest interaction system (T14.3).</summary>
    public InteractionSystem Interaction { get; }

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
        LocalizationService? localization = null)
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

        ActionStateSystem actionStates = new(entities, input, events);
        DialogueOverlay dialogue = new();
        world.AddSystem(new AISystem(entities));
        world.AddSystem(new NpcRoutineSystem(entities, dialogue));
        world.AddSystem(new BossSystem(entities, events));
        world.AddSystem(new StealthSystem(entities, input, items, events));
        world.AddSystem(new DreadHallucinationSystem(entities, events));
        world.AddSystem(actionStates);
        world.AddSystem(new MovementSystem(entities, input));
        world.AddSystem(new CollisionSystem(entities));
        world.AddSystem(worldProps);
        world.AddSystem(new MeleeCombatSystem(entities, events, camera, items));
        world.AddSystem(new DefenseSystem(entities, events, input));
        world.AddSystem(new ProjectileSystem(entities, events, items, camera));
        world.AddSystem(loot);
        world.AddSystem(progression);
        world.AddSystem(telemetry);
        world.AddSystem(campfire);
        InteractionSystem interaction = new(entities, events, input, quests, progression, items, dialogue);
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

        return new GameplayPipelineResult(actionStates, floatingText, cleanup, interaction);
    }
}
