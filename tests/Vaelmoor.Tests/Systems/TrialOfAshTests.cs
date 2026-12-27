using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Services;
using Vaelmoor.Systems;

using Xunit;

namespace Vaelmoor.Tests.Systems;

/// <summary>
/// Camp Trial of Ash boss rush (T21.3): authored wave order, defeated-boss gating, safe camp return and the
/// XP-free practice rule.
/// </summary>
public sealed class TrialOfAshTests : IDisposable
{
    private readonly EntityManager _entities = new();
    private readonly EventBus _events = new();
    private readonly InputService _input;
    private readonly QuestService _quests;
    private readonly ZoneTransitionService _zones;
    private readonly TrialOfAshService _trial;
    private readonly PlayerDeathSystem _death;
    private readonly List<TrialOfAshFinishedEvent> _finished = new();
    private readonly IReadOnlyDictionary<string, EnemyDefinition> _enemies;

    public TrialOfAshTests()
    {
        _input = new InputService(new IdleInputSource());
        _enemies = DataLoader.LoadEnemies();
        _quests = new QuestService(
            _entities,
            _events,
            new Dictionary<string, QuestDefinition>(StringComparer.OrdinalIgnoreCase),
            _enemies);
        _zones = new ZoneTransitionService(
            _entities,
            _events,
            CreateZones(),
            _enemies,
            _ => CreateLayout());
        _death = new PlayerDeathSystem(_entities, _events, _input);
        _trial = new TrialOfAshService(_entities, _events, _enemies, _zones, _quests);
        _events.Subscribe<TrialOfAshFinishedEvent>(_finished.Add);
    }

    public void Dispose()
    {
        _trial.Dispose();
        _death.Dispose();
        _quests.Dispose();
    }

    [Fact]
    public void NoDefeatedBossKeepsTheBrazierClosed()
    {
        Assert.False(_trial.HasAvailableBosses);
        Assert.False(_trial.TryStart(CreatePlayer()));

        Assert.False(_trial.IsActive);
        Assert.Empty(_finished);
    }

    [Fact]
    public void WavesSpawnInAuthoredOrderAndOnlyWithDefeatedBosses()
    {
        _quests.SetWorldFlag(TrialOfAshService.BossDefeatedFlag("VoidShepherd"));
        _quests.SetWorldFlag(TrialOfAshService.BossDefeatedFlag("CryptWarden"));

        int player = CreatePlayer();

        Assert.True(_trial.TryStart(player));
        Assert.True(_trial.IsActive);
        Assert.Equal(2, _trial.WaveCount);
        Assert.Equal("CryptWarden", _trial.CurrentBossId);
        Assert.Equal("TrialArena", _zones.ActiveZoneId);

        Kill(_trial.ActiveBossEntity, player);

        Assert.Equal("VoidShepherd", _trial.CurrentBossId);
        Assert.Equal(1, _trial.WaveIndex);
    }

    [Fact]
    public void TrialBossPaysNoExperienceOrGold()
    {
        _quests.SetWorldFlag(TrialOfAshService.BossDefeatedFlag("CryptWarden"));
        int player = CreatePlayer();

        Assert.True(_trial.TryStart(player));

        StatsComponent boss = _entities.GetPool<StatsComponent>().Get(_trial.ActiveBossEntity);
        Assert.Equal(0, boss.XPReward);
        Assert.Equal(0f, boss.GoldDropMultiplier);
    }

    [Fact]
    public void VictoryReturnsThePlayerToCampAndClearsTheWave()
    {
        _quests.SetWorldFlag(TrialOfAshService.BossDefeatedFlag("CryptWarden"));
        int player = CreatePlayer();

        Assert.True(_trial.TryStart(player));
        int boss = _trial.ActiveBossEntity;
        Kill(boss, player);

        Assert.False(_trial.IsActive);
        Assert.Equal("VaelmoorCamp", _zones.ActiveZoneId);
        Assert.False(_entities.IsAlive(boss));

        TrialOfAshFinishedEvent finished = Assert.Single(_finished);
        Assert.True(finished.Victory);
        Assert.Equal(1, finished.WavesCleared);
    }

    [Fact]
    public void DeathInTheTrialKeepsExperienceAndReturnsToCamp()
    {
        _quests.SetWorldFlag(TrialOfAshService.BossDefeatedFlag("CryptWarden"));
        int player = CreatePlayer();
        ref StatsComponent stats = ref _entities.GetPool<StatsComponent>().Get(player);
        stats.CurrentXP = 200;

        Assert.True(_trial.TryStart(player));
        Assert.True(_death.IsXpPenaltySuppressed);

        stats.CurrentHealth = 0f;
        _events.Publish(new EntityDiedEvent(player, EntityManager.InvalidEntity));

        Assert.Equal(200, _entities.GetPool<StatsComponent>().Get(player).CurrentXP);
        Assert.Equal(0, _death.LastLostXp);
        Assert.False(_trial.IsActive);
        Assert.Equal("VaelmoorCamp", _zones.ActiveZoneId);

        TrialOfAshFinishedEvent finished = Assert.Single(_finished);
        Assert.False(finished.Victory);
    }

    [Fact]
    public void LeavingTheArenaEndsTheRunAndRestoresTheDeathPenalty()
    {
        _quests.SetWorldFlag(TrialOfAshService.BossDefeatedFlag("CryptWarden"));
        int player = CreatePlayer();

        Assert.True(_trial.TryStart(player));
        _events.Publish(new ZoneChangedEvent("CursedWoods", "ambient_woods"));

        Assert.False(_trial.IsActive);
        Assert.False(_death.IsXpPenaltySuppressed);
    }

    private int CreatePlayer()
    {
        int player = _entities.CreateEntity();
        _entities.AddComponent(player, new TransformComponent(new Vector2(700f, 900f)));
        _entities.AddComponent(player, new PlayerTagComponent());
        _entities.AddComponent(player, new StatsComponent("Vanguard", DefensiveStyle.ParryBlock)
        {
            Level = 1,
            NextLevelXP = 1_000,
            CurrentHealth = 100f,
            MaxHealth = 100f,
            CurrentStamina = 100f,
            MaxStamina = 100f,
        });

        return player;
    }

    private void Kill(int entity, int killer)
    {
        _events.Publish(new EntityDiedEvent(entity, killer));
    }

    private static Dictionary<string, ZoneDefinition> CreateZones()
    {
        ZoneDefinition camp = new()
        {
            Id = TrialOfAshService.CampZoneId,
            Kind = ZoneKind.Safe,
            MapPath = "Maps/vaelmoor_camp.png",
            GroundTextureKey = "zone_camp_ground",
            WallTextureKey = "wall_camp",
            AmbientAudioKey = "ambient_camp",
            BiomeTags = new[] { "Camp" },
            EntryPoints = new Dictionary<string, Point>(StringComparer.OrdinalIgnoreCase)
            {
                ["default"] = new Point(10, 5),
                [TrialOfAshService.CampEntryTag] = new Point(10, 5),
            },
        };

        ZoneDefinition arena = new()
        {
            Id = TrialOfAshService.ArenaZoneId,
            Kind = ZoneKind.Dark,
            MapPath = "Maps/trial_arena.png",
            GroundTextureKey = "zone_camp_ground",
            WallTextureKey = "wall_camp",
            AmbientAudioKey = "ambient_camp",
            BiomeTags = new[] { "Camp" },
            AmbientDarkness = 0.35f,
            LanternLightRadius = 260f,
            UnlitLightRadius = 90f,
            EntryPoints = new Dictionary<string, Point>(StringComparer.OrdinalIgnoreCase)
            {
                ["default"] = new Point(11, 15),
            },
        };

        return new Dictionary<string, ZoneDefinition>(StringComparer.OrdinalIgnoreCase)
        {
            [camp.Id] = camp,
            [arena.Id] = arena,
        };
    }

    private static ZoneMapLayout CreateLayout()
    {
        Color[] pixels = new Color[24 * 18];
        Array.Fill(pixels, new Color(72, 66, 58, 255));
        return ZoneLoaderService.ParseLayout(pixels, 24, 18);
    }

    private sealed class IdleInputSource : IInputSource
    {
        public InputSnapshot Poll()
        {
            return new InputSnapshot
            {
                Keyboard = new KeyboardState(),
                Mouse = default,
                GamePad = new GamePadState(),
            };
        }
    }
}
