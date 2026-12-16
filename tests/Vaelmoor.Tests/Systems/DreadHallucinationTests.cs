using Microsoft.Xna.Framework;

using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Services;
using Vaelmoor.Systems;

using Xunit;

namespace Vaelmoor.Tests.Systems;

/// <summary>
/// T7.4 high-Dread hallucination gate: threshold and intensity rules, deterministic phantom cues, light-dissolving
/// shadow stalkers, the stalker cap, the zero-allocation hot path and the event-driven audio route.
/// </summary>
public sealed class DreadHallucinationTests
{
    private const float FrameTime = 1f / 60f;

    private readonly EntityManager _entities = new();
    private readonly EventBus _events = new();
    private readonly DreadHallucinationSystem _system;

    public DreadHallucinationTests()
    {
        _system = new DreadHallucinationSystem(_entities, _events);
    }

    [Theory]
    [InlineData(0f, 0f)]
    [InlineData(79.99f, 0f)]
    [InlineData(80f, 0f)]
    [InlineData(90f, 0.5f)]
    [InlineData(100f, 1f)]
    [InlineData(140f, 1f)]
    public void IntensityScalesFromTheTerrifiedThresholdToFullDread(float dread, float expected)
    {
        Assert.Equal(expected, DreadHallucinationSystem.GetIntensity(dread), precision: 3);
    }

    [Fact]
    public void IntervalsShortenAsIntensityRises()
    {
        Assert.True(
            DreadHallucinationSystem.GetPhantomSoundInterval(1f)
            < DreadHallucinationSystem.GetPhantomSoundInterval(0f));
        Assert.True(
            DreadHallucinationSystem.GetStalkerSpawnInterval(1f)
            < DreadHallucinationSystem.GetStalkerSpawnInterval(0f));
        Assert.Equal(
            DreadHallucinationSystem.PhantomSoundIntervalMax,
            DreadHallucinationSystem.GetPhantomSoundInterval(0f),
            precision: 3);
        Assert.Equal(
            DreadHallucinationSystem.StalkerSpawnIntervalMax,
            DreadHallucinationSystem.GetStalkerSpawnInterval(0f),
            precision: 3);
        Assert.InRange(
            DreadHallucinationSystem.GetPhantomSoundInterval(0.5f),
            DreadHallucinationSystem.PhantomSoundIntervalMin,
            DreadHallucinationSystem.PhantomSoundIntervalMax);
        Assert.InRange(
            DreadHallucinationSystem.GetStalkerSpawnInterval(0.5f),
            DreadHallucinationSystem.StalkerSpawnIntervalMin,
            DreadHallucinationSystem.StalkerSpawnIntervalMax);
        Assert.True(
            DreadHallucinationSystem.GetPhantomSoundInterval(0.5f)
            < DreadHallucinationSystem.GetPhantomSoundInterval(0f));
        Assert.True(
            DreadHallucinationSystem.GetStalkerSpawnInterval(0.5f)
            < DreadHallucinationSystem.GetStalkerSpawnInterval(0f));
    }

    [Fact]
    public void BelowTheTerrifiedThresholdNoCueIsPublishedAndNoStalkerSpawns()
    {
        List<PhantomSoundEvent> cues = new();
        _events.Subscribe<PhantomSoundEvent>(cues.Add);
        CreatePlayer(dread: 79f, ZoneKind.Dark, lanternLit: false);

        Step(40f);

        Assert.Empty(cues);
        Assert.Equal(0, _system.ActivePhantomCount);
    }

    [Fact]
    public void SafeZoneNeverHallucinates()
    {
        List<PhantomSoundEvent> cues = new();
        _events.Subscribe<PhantomSoundEvent>(cues.Add);
        CreatePlayer(dread: 100f, ZoneKind.Safe, lanternLit: false);

        Step(40f);

        Assert.Empty(cues);
        Assert.Equal(0, _system.ActivePhantomCount);
    }

    [Fact]
    public void TerrifiedDreadPublishesAPhantomCueBehindThePlayer()
    {
        List<PhantomSoundEvent> cues = new();
        _events.Subscribe<PhantomSoundEvent>(cues.Add);
        int player = CreatePlayer(dread: 100f, ZoneKind.Dark, lanternLit: false, position: new Vector2(500f, 500f));

        Step(3f);

        PhantomSoundEvent cue = Assert.Single(cues);
        Assert.Equal(player, cue.PlayerId);
        Assert.Contains(
            cue.CueKey,
            new[]
            {
                AudioService.PhantomWhisperCue,
                AudioService.PhantomFootstepCue,
                AudioService.PhantomBreathCue,
            });
        Assert.InRange(cue.Pitch, -DreadHallucinationSystem.PhantomPitchRange, DreadHallucinationSystem.PhantomPitchRange);

        float distance = Vector2.Distance(cue.Position, new Vector2(500f, 500f));
        Assert.Equal(DreadHallucinationSystem.PhantomSoundDistance, distance, precision: 3);
    }

    [Fact]
    public void SameSeedProducesTheSameCueSequenceAndStalkerPositions()
    {
        Scenario first = RunScenario(seed: 0x1234_5678u);
        Scenario second = RunScenario(seed: 0x1234_5678u);

        Assert.Equal(first.Cues.Count, second.Cues.Count);
        Assert.NotEmpty(first.Cues);

        for (int i = 0; i < first.Cues.Count; i++)
        {
            Assert.Equal(first.Cues[i].CueKey, second.Cues[i].CueKey);
            Assert.Equal(first.Cues[i].Pitch, second.Cues[i].Pitch);
            Assert.Equal(first.Cues[i].Position, second.Cues[i].Position);
        }

        Assert.Equal(first.PhantomPositions.Count, second.PhantomPositions.Count);
        Assert.NotEmpty(first.PhantomPositions);

        for (int i = 0; i < first.PhantomPositions.Count; i++)
        {
            Assert.Equal(first.PhantomPositions[i], second.PhantomPositions[i]);
        }
    }

    [Fact]
    public void DifferentSeedsProduceDifferentCueSequences()
    {
        Scenario first = RunScenario(seed: 0x1234_5678u);
        Scenario second = RunScenario(seed: 0x0BAD_F00Du);

        Assert.NotEqual(
            string.Join('|', first.Cues.ConvertAll(cue => cue.CueKey)),
            string.Join('|', second.Cues.ConvertAll(cue => cue.CueKey)));
    }

    [Fact]
    public void StalkerSpawnsOutsideTheLanternLightRadius()
    {
        int player = CreatePlayer(dread: 80f, ZoneKind.Dark, lanternLit: false, lightRadius: 260f);

        // Intensity 0 keeps the longest spawn interval: one stalker after 18 s.
        int frames = 0;

        while (_system.ActivePhantomCount == 0 && frames < 60 * 25)
        {
            _system.Update(FrameTime);
            frames++;
        }

        Assert.Equal(1, _system.ActivePhantomCount);

        int phantom = FirstPhantomEntity();
        Vector2 phantomPosition = _entities.GetPool<TransformComponent>().Get(phantom).Position;
        Vector2 playerPosition = _entities.GetPool<TransformComponent>().Get(player).Position;
        float distance = Vector2.Distance(phantomPosition, playerPosition);
        float clearRadius = 260f + DreadHallucinationSystem.PhantomSpawnMargin;

        // The spawn frame already integrates one stalker step toward the player.
        Assert.True(distance >= clearRadius - DreadHallucinationSystem.PhantomSpeed * FrameTime);
        Assert.True(distance <= clearRadius + DreadHallucinationSystem.PhantomSpawnDistanceRange);
    }

    [Fact]
    public void StalkerDriftsTowardThePlayerInTheDark()
    {
        int player = CreatePlayer(dread: 90f, ZoneKind.Dark, lanternLit: false, lightRadius: 200f);
        int phantom = CreatePhantom(player, new Vector2(700f, 0f));
        _entities.GetPool<HallucinationComponent>().Get(player).IsHallucinating = true;
        CollisionSystem collision = new(_entities);

        for (int i = 0; i < 60; i++)
        {
            _system.Update(FrameTime);
            collision.Update(FrameTime);
        }

        Vector2 position = _entities.GetPool<TransformComponent>().Get(phantom).Position;
        Assert.True(position.X < 700f);
        Assert.InRange(Vector2.Distance(position, Vector2.Zero), 640f, 700f);
        Assert.False(_entities.GetPool<PhantomComponent>().Get(phantom).IsDissolving);
        Assert.True(_entities.GetPool<SpriteComponent>().Get(phantom).Tint.A > 0);
    }

    [Fact]
    public void LitLanternDissolvesAndDestroysAStalkerInsideTheLightRadius()
    {
        int player = CreatePlayer(dread: 95f, ZoneKind.Dark, lanternLit: true, lightRadius: 200f);
        int phantom = CreatePhantom(player, new Vector2(100f, 0f));

        Step(DreadHallucinationSystem.PhantomDissolveSeconds + 0.3f);

        Assert.False(_entities.IsAlive(phantom));
        Assert.Equal(0, _system.ActivePhantomCount);
    }

    [Fact]
    public void UnlitLanternKeepsAStalkerInsideTheLightRadiusAlive()
    {
        int player = CreatePlayer(dread: 95f, ZoneKind.Dark, lanternLit: false, lightRadius: 200f);
        int phantom = CreatePhantom(player, new Vector2(150f, 0f));

        Step(0.5f);

        Assert.True(_entities.IsAlive(phantom));
        PhantomComponent component = _entities.GetPool<PhantomComponent>().Get(phantom);
        Assert.False(component.IsDissolving);
        Assert.True(component.Opacity > 0f);
    }

    [Fact]
    public void DroppingBelowTheTerrifiedThresholdDissolvesTheStalkers()
    {
        int player = CreatePlayer(dread: 90f, ZoneKind.Dark, lanternLit: false, lightRadius: 200f);
        int phantom = CreatePhantom(player, new Vector2(600f, 0f));

        Step(0.2f);
        Assert.True(_entities.IsAlive(phantom));

        _entities.GetPool<StatsComponent>().Get(player).CurrentDread = 40f;
        Step(DreadHallucinationSystem.PhantomDissolveSeconds + 0.3f);

        Assert.False(_entities.IsAlive(phantom));
        Assert.Equal(0, _system.ActivePhantomCount);
    }

    [Fact]
    public void DyingPlayerDissolvesTheStalkers()
    {
        int player = CreatePlayer(dread: 90f, ZoneKind.Dark, lanternLit: false, lightRadius: 200f);
        int phantom = CreatePhantom(player, new Vector2(600f, 0f));

        Step(0.2f);
        _entities.GetPool<StatsComponent>().Get(player).CurrentHealth = 0f;
        Step(DreadHallucinationSystem.PhantomDissolveSeconds + 0.3f);

        Assert.False(_entities.IsAlive(phantom));
    }

    [Fact]
    public void DestroyedOwnerDissolvesTheStalkerWithoutCrashing()
    {
        int player = CreatePlayer(dread: 90f, ZoneKind.Dark, lanternLit: false, lightRadius: 200f);
        int phantom = CreatePhantom(player, new Vector2(600f, 0f));

        Step(0.2f);
        Assert.True(_entities.IsAlive(phantom));

        _entities.DestroyEntity(player);
        Step(DreadHallucinationSystem.PhantomDissolveSeconds + 0.3f);

        Assert.False(_entities.IsAlive(phantom));
        Assert.Equal(0, _system.ActivePhantomCount);
    }

    [Fact]
    public void NeverMoreThanTheMaximumNumberOfStalkersAlive()
    {
        CreatePlayer(dread: 100f, ZoneKind.Dark, lanternLit: false, lightRadius: 160f);

        int highest = 0;

        for (int i = 0; i < 60 * 60; i++)
        {
            _system.Update(FrameTime);
            highest = Math.Max(highest, _system.ActivePhantomCount);
            Assert.True(_system.ActivePhantomCount <= DreadHallucinationSystem.MaxActivePhantoms);
        }

        Assert.InRange(highest, 1, DreadHallucinationSystem.MaxActivePhantoms);
    }

    [Fact]
    public void TouchingThePlayerDissolvesTheStalkerEvenInTheDark()
    {
        int player = CreatePlayer(dread: 90f, ZoneKind.Dark, lanternLit: false, lightRadius: 200f);
        int phantom = CreatePhantom(player, new Vector2(10f, 0f));

        Step(0.2f);

        Assert.True(_entities.GetPool<PhantomComponent>().Get(phantom).IsDissolving);
        Assert.Equal(0f, _entities.GetPool<VelocityComponent>().Get(phantom).Velocity.Length(), precision: 3);
    }

    [Fact]
    public void PhantomSoundReachesAudioServiceThroughTheEventBus()
    {
        using FakeAudioOutput output = new();
        using AudioService audio = new(_entities, _events, output);
        CreatePlayer(dread: 100f, ZoneKind.Dark, lanternLit: false, position: Vector2.Zero);
        audio.Update(0f);

        Step(3f);

        Assert.NotEmpty(output.Plays);
        Assert.Contains(
            output.Plays[0].Key,
            new[]
            {
                AudioService.PhantomWhisperCue,
                AudioService.PhantomFootstepCue,
                AudioService.PhantomBreathCue,
            });
        Assert.True(output.Plays[0].Volume > 0f);
    }

    [Fact]
    public void SteadyStateUpdateAllocatesNothing()
    {
        int player = CreatePlayer(dread: 90f, ZoneKind.Dark, lanternLit: false, lightRadius: 200f);
        CreatePhantom(player, new Vector2(700f, 0f));

        ref HallucinationComponent hallucination = ref _entities.GetPool<HallucinationComponent>().Get(player);
        hallucination.IsHallucinating = true;
        hallucination.PhantomSoundTimer = 1000f;
        hallucination.StalkerSpawnTimer = 1000f;

        // Warm up the JIT and every reachable code path before measuring.
        for (int i = 0; i < 10; i++)
        {
            _system.Update(FrameTime);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();

        for (int i = 0; i < 60; i++)
        {
            _system.Update(FrameTime);
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, allocated);
    }

    private static Scenario RunScenario(uint seed)
    {
        EntityManager entities = new();
        EventBus events = new();
        DreadHallucinationSystem system = new(entities, events);
        List<PhantomSoundEvent> cues = new();
        events.Subscribe<PhantomSoundEvent>(cues.Add);

        CreatePlayer(
            entities,
            dread: 95f,
            ZoneKind.Dark,
            lanternLit: false,
            lightRadius: 260f,
            position: Vector2.Zero,
            seed: seed);

        for (int i = 0; i < 15 * 60; i++)
        {
            system.Update(FrameTime);
        }

        List<Vector2> phantomPositions = new();
        ReadOnlySpan<int> phantoms = entities.GetPool<PhantomComponent>().Entities;
        ComponentPool<TransformComponent> transforms = entities.GetPool<TransformComponent>();

        for (int i = 0; i < phantoms.Length; i++)
        {
            phantomPositions.Add(transforms.Get(phantoms[i]).Position);
        }

        List<CueSnapshot> snapshots = new(cues.Count);

        for (int i = 0; i < cues.Count; i++)
        {
            snapshots.Add(new CueSnapshot(cues[i].CueKey, cues[i].Pitch, cues[i].Position));
        }

        return new Scenario(snapshots, phantomPositions);
    }

    private int CreatePlayer(
        float dread,
        ZoneKind kind,
        bool lanternLit,
        float lightRadius = 260f,
        Vector2 position = default,
        uint seed = 0x1234_5678u)
    {
        return CreatePlayer(_entities, dread, kind, lanternLit, lightRadius, position, seed);
    }

    private static int CreatePlayer(
        EntityManager entities,
        float dread,
        ZoneKind kind,
        bool lanternLit,
        float lightRadius,
        Vector2 position,
        uint seed)
    {
        int player = entities.CreateEntity();

        entities.AddComponent(player, new TransformComponent(position));
        entities.AddComponent(player, new VelocityComponent(180f));
        entities.AddComponent(player, new PlayerTagComponent());
        entities.AddComponent(player, new FactionComponent(Faction.Player));
        entities.AddComponent(player, new StatsComponent("Vanguard", DefensiveStyle.ParryBlock)
        {
            CurrentHealth = 100f,
            MaxHealth = 100f,
            CurrentStamina = 100f,
            MaxStamina = 100f,
            StaminaRegenRate = 10f,
            CurrentDread = dread,
            LanternFuel = 100f,
        });
        entities.AddComponent(player, new StealthComponent(isLanternLit: lanternLit));
        entities.AddComponent(player, new HallucinationComponent(seed));
        entities.AddComponent(player, new ZoneComponent(
            "CursedWoods",
            kind,
            "zone_woods_ground",
            "wall_woods",
            "ambient_woods",
            ambientDarkness: 0.5f,
            lanternLightRadius: lightRadius,
            unlitLightRadius: 80f));

        return player;
    }

    private int CreatePhantom(int owner, Vector2 position)
    {
        int phantom = _entities.CreateEntity();

        _entities.AddComponent(phantom, new TransformComponent(position));
        _entities.AddComponent(phantom, new VelocityComponent(DreadHallucinationSystem.PhantomSpeed));
        _entities.AddComponent(phantom, new ColliderComponent(
            (int)DreadHallucinationSystem.PhantomColliderSize,
            (int)DreadHallucinationSystem.PhantomColliderSize,
            isSolid: false));
        _entities.AddComponent(phantom, new SpriteComponent(DreadHallucinationSystem.PhantomTextureKey));
        _entities.AddComponent(phantom, new PhantomComponent(owner));

        return phantom;
    }

    private int FirstPhantomEntity()
    {
        ReadOnlySpan<int> phantoms = _entities.GetPool<PhantomComponent>().Entities;
        Assert.True(phantoms.Length > 0);
        return phantoms[0];
    }

    private void Step(float seconds)
    {
        int steps = Math.Max(1, (int)MathF.Ceiling(seconds / FrameTime));

        for (int i = 0; i < steps; i++)
        {
            _system.Update(FrameTime);
        }
    }

    private readonly record struct CueSnapshot(string CueKey, float Pitch, Vector2 Position);

    private readonly record struct Scenario(List<CueSnapshot> Cues, List<Vector2> PhantomPositions);

    private readonly record struct PlayCall(string Key, float Volume, float Pitch);

    private sealed class FakeAudioOutput : IAudioOutput
    {
        public List<PlayCall> Plays { get; } = new();

        public void Play(string key, float volume, float pitch)
        {
            Plays.Add(new PlayCall(key, volume, pitch));
        }

        public void StartLoop(string key, float volume)
        {
        }

        public void SetLoopVolume(string key, float volume)
        {
        }

        public void StopLoop(string key)
        {
        }

        public void StopAll()
        {
        }

        public void Dispose()
        {
        }
    }
}
