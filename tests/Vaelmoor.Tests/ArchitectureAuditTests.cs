using System.Reflection;

using Microsoft.Xna.Framework;

using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Services;
using Vaelmoor.Systems;

using Xunit;

namespace Vaelmoor.Tests;

/// <summary>
/// Architecture guards for AGENTS.md (V1): every system is registered in the deterministic gameplay world,
/// components stay pure data that never references systems or services, and steady-state gameplay updates with
/// active combat and hallucinations allocate nothing on the heap.
/// </summary>
public sealed class ArchitectureAuditTests
{
    private const float FrameTime = 0.016f;

    [Fact]
    public void EverySystemTypeIsRegisteredInTheGameplayWorld()
    {
        using AuditWorld world = new();

        HashSet<Type> registered = new();

        for (int i = 0; i < world.World.Systems.Count; i++)
        {
            registered.Add(world.World.Systems[i].GetType());
        }

        Assembly assembly = typeof(World).Assembly;
        List<Type> systemTypes = assembly
            .GetTypes()
            .Where(type => type.IsClass && !type.IsAbstract && typeof(ISystem).IsAssignableFrom(type))
            .ToList();

        Assert.NotEmpty(systemTypes);

        foreach (Type systemType in systemTypes)
        {
            Assert.True(
                registered.Contains(systemType),
                $"System '{systemType.FullName}' is not registered in the gameplay World.");
        }
    }

    [Fact]
    public void ComponentTypesDoNotReferenceSystemsOrServices()
    {
        Assembly assembly = typeof(World).Assembly;
        List<Type> componentTypes = assembly
            .GetTypes()
            .Where(type => type.Namespace == "Vaelmoor.Components"
                && (type.IsNested ? type.DeclaringType?.Namespace == "Vaelmoor.Components" : true))
            .ToList();

        Assert.NotEmpty(componentTypes);

        foreach (Type componentType in componentTypes)
        {
            AssertDoesNotReferenceForbiddenNamespace(componentType.BaseType);

            foreach (Type interfaceType in componentType.GetInterfaces())
            {
                AssertDoesNotReferenceForbiddenNamespace(interfaceType);
            }

            const BindingFlags flags = BindingFlags.Instance
                | BindingFlags.Static
                | BindingFlags.Public
                | BindingFlags.NonPublic
                | BindingFlags.DeclaredOnly;

            foreach (FieldInfo field in componentType.GetFields(flags))
            {
                AssertDoesNotReferenceForbiddenNamespace(field.FieldType);
            }

            foreach (PropertyInfo property in componentType.GetProperties(flags))
            {
                AssertDoesNotReferenceForbiddenNamespace(property.PropertyType);
            }

            foreach (MethodBase method in componentType.GetMethods(flags).Cast<MethodBase>().Concat(componentType.GetConstructors(flags)))
            {
                if (method is MethodInfo methodInfo)
                {
                    AssertDoesNotReferenceForbiddenNamespace(methodInfo.ReturnType);
                }

                foreach (ParameterInfo parameter in method.GetParameters())
                {
                    AssertDoesNotReferenceForbiddenNamespace(parameter.ParameterType);
                }
            }
        }
    }

    [Fact]
    public void HeadlessWorldUpdateWithCombatAndHallucinationsAllocatesNothingInSteadyState()
    {
        using AuditWorld world = new();

        int player = world.CreatePlayer(new Vector2(400f, 300f));
        world.SpawnEnemy("DireWolf", new Vector2(450f, 300f));
        world.SpawnEnemy("DireWolf", new Vector2(350f, 300f));

        // Warm-up lets phantom stalkers spawn, enemy attacks cycle and all reusable buffers reach steady state.
        for (int i = 0; i < 1500; i++)
        {
            world.World.Update(FrameTime);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();

        for (int i = 0; i < 100; i++)
        {
            world.World.Update(FrameTime);
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, allocated);
        Assert.True(world.Entities.IsAlive(player));
        Assert.True(world.PhantomCount > 0, "The hallucination system never spawned a phantom stalker during warm-up.");
    }

    private static void AssertDoesNotReferenceForbiddenNamespace(Type? type)
    {
        if (type is null)
        {
            return;
        }

        string? ns = type.Namespace;

        Assert.False(
            ns == "Vaelmoor.Systems" || ns == "Vaelmoor.Services",
            $"Component type references forbidden namespace in type '{type.FullName}'.");

        if (type.HasElementType)
        {
            AssertDoesNotReferenceForbiddenNamespace(type.GetElementType());
        }

        if (type.IsGenericType)
        {
            foreach (Type argument in type.GetGenericArguments())
            {
                AssertDoesNotReferenceForbiddenNamespace(argument);
            }
        }
    }

    private sealed class AuditWorld : IDisposable
    {
        private const float PlayerSpeed = 180f;

        private readonly List<string> _warnings = new();
        private readonly IReadOnlyDictionary<string, ClassDefinition> _classes;
        private readonly IReadOnlyDictionary<string, EnemyDefinition> _enemies;
        private readonly IReadOnlyDictionary<string, ItemDefinition> _items;
        private readonly BestiaryService _bestiary;
        private readonly QuestService _quests;
        private readonly ProgressionSystem _progression;
        private readonly LootSystem _loot;
        private readonly RunTelemetry _telemetry;
        private readonly EntityCleanupSystem _cleanup;
        private readonly PlayerDeathSystem _death;

        public AuditWorld()
        {
            Entities = new EntityManager();
            Events = new EventBus();
            World = new World(Entities, Events);
            Input = new InputService(new IdleInputSource());
            Camera = new Camera2D();

            _classes = DataLoader.LoadClasses(_warnings.Add);
            _enemies = DataLoader.LoadEnemies(_warnings.Add);
            IReadOnlyDictionary<string, ZoneDefinition> zones = ZoneLoaderService.LoadZones(_warnings.Add);
            IReadOnlyDictionary<string, DropTableDefinition> dropTables = DropTableLoader.LoadDropTables(_warnings.Add);
            _items = ItemLoader.LoadItems(_warnings.Add);
            IReadOnlyDictionary<string, QuestDefinition> questDefinitions = QuestLoader.LoadQuests(_warnings.Add);
            SkillCatalog skills = SkillLoader.LoadSkills(_warnings.Add);

            _bestiary = new BestiaryService(Entities, Events);
            _quests = new QuestService(Entities, Events, questDefinitions, _enemies);
            _progression = new ProgressionSystem(Entities, Events, _enemies, skills);
            _loot = new LootSystem(Entities, Events, _enemies, dropTables, Input, new Random(7), _items);
            _telemetry = new RunTelemetry(Entities, Events);
            _death = new PlayerDeathSystem(Entities, Events, Input);

            WorldPropSystem worldProps = new(Entities, Events, Input, _bestiary);
            ZoneSetPieceService setPieces = new(Entities, zones, _enemies, _items, Events, Input, _quests, _warnings.Add);
            CampfireSystem campfire = new(Entities, Events, Input);
            ZoneTransitionService zoneTransitions = new(Entities, Events, zones, _enemies, _ => null, _warnings.Add);

            GameplayPipelineResult pipeline = GameplaySystemPipeline.Register(
                World,
                Input,
                Camera,
                _items,
                _enemies,
                dropTables,
                skills,
                _bestiary,
                _quests,
                _progression,
                worldProps,
                _loot,
                _telemetry,
                campfire,
                zoneTransitions,
                _death,
                setPieces: setPieces);

            _cleanup = pipeline.Cleanup;
        }

        public EntityManager Entities { get; }

        public EventBus Events { get; }

        public World World { get; }

        public InputService Input { get; }

        public Camera2D Camera { get; }

        public int PhantomCount => Entities.GetPool<PhantomComponent>().Entities.Length;

        public int CreatePlayer(Vector2 position)
        {
            ClassDefinition vanguard = _classes["Vanguard"];
            StatsComponent stats = DataLoader.CreateStats(vanguard);
            stats.MaxHealth = 100_000f;
            stats.CurrentHealth = 100_000f;
            stats.MaxStamina = 10_000f;
            stats.CurrentStamina = 10_000f;
            stats.CurrentDread = StatsComponent.MaxDread;
            stats.LanternFuel = StatsComponent.MaxLanternFuel;

            int player = Entities.CreateEntity();
            Entities.AddComponent(player, new TransformComponent(position, Vector2.UnitX));
            Entities.AddComponent(player, new VelocityComponent(PlayerSpeed));
            Entities.AddComponent(player, new PlayerTagComponent());
            Entities.AddComponent(player, new FactionComponent(Faction.Player));
            Entities.AddComponent(player, new ColliderComponent(28, 22, isSolid: false));
            Entities.AddComponent(player, new SpriteComponent("player/vanguard", SpriteComponent.DefaultFrameSize, Color.White));
            Entities.AddComponent(player, new ActionStateComponent(ActionPhase.None));
            Entities.AddComponent(player, new SpriteAnimationComponent(AnimationClip.Idle));
            Entities.AddComponent(player, stats);
            Entities.AddComponent(player, new DefenseComponent(stats.DefensiveStyle) { GuardCapable = true });
            Entities.AddComponent(player, new VisualTransformComponent("wpn_sword", "shd_iron"));
            Entities.AddComponent(player, new StealthComponent());
            Entities.AddComponent(player, new HallucinationComponent((uint)player ^ HallucinationComponent.DefaultSeed));
            Entities.AddComponent(player, new InventoryComponent());
            Entities.AddComponent(player, new EquipmentComponent());
            Entities.AddComponent(player, new SkillComponent());
            Entities.AddComponent(player, new ZoneComponent(
                "AshSwamp",
                ZoneKind.Dark,
                "zone_swamp_ground",
                "zone_swamp_wall",
                string.Empty,
                ambientDarkness: 1f,
                lanternLightRadius: 260f,
                unlitLightRadius: 90f));
            return player;
        }

        public int SpawnEnemy(string enemyId, Vector2 position)
        {
            return DataLoader.SpawnEnemy(Entities, _enemies[enemyId], position, 0);
        }

        public void Dispose()
        {
            _cleanup.Dispose();
            _death.Dispose();
            _quests.Dispose();
            _bestiary.Dispose();
            _loot.Dispose();
            _progression.Dispose();
            _telemetry.Dispose();
        }
    }

    private sealed class IdleInputSource : IInputSource
    {
        public InputSnapshot Poll()
        {
            return default;
        }
    }
}
