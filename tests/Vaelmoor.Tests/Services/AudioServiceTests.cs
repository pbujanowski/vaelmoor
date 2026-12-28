using Microsoft.Xna.Framework;

using Vaelmoor.Components;
using Vaelmoor.Services;

using Xunit;

namespace Vaelmoor.Tests.Services;

public sealed class AudioServiceTests : IDisposable
{
    private readonly EntityManager _entities = new();
    private readonly EventBus _events = new();
    private readonly FakeAudioOutput _output = new();
    private readonly AudioService _audio;

    public AudioServiceTests()
    {
        _audio = new AudioService(_entities, _events, _output, crossfadeSeconds: 1f);
    }

    public void Dispose()
    {
        _audio.Dispose();
    }

    [Fact]
    public void ConstructorRejectsNullDependencies()
    {
        Assert.Throws<ArgumentNullException>(() => new AudioService(null!, _events, _output));
        Assert.Throws<ArgumentNullException>(() => new AudioService(_entities, null!, _output));
        Assert.Throws<ArgumentNullException>(() => new AudioService(_entities, _events, null!));
    }

    [Fact]
    public void SubscribesToEveryCueEvent()
    {
        Assert.Equal(1, _events.SubscriberCount<DamageDealtEvent>());
        Assert.Equal(1, _events.SubscriberCount<EntityDiedEvent>());
        Assert.Equal(1, _events.SubscriberCount<ItemCollectedEvent>());
        Assert.Equal(1, _events.SubscriberCount<HitDefendedEvent>());
        Assert.Equal(1, _events.SubscriberCount<DreadThresholdChangedEvent>());
        Assert.Equal(1, _events.SubscriberCount<PhantomSoundEvent>());
        Assert.Equal(1, _events.SubscriberCount<ZoneChangedEvent>());
        Assert.Equal(1, _events.SubscriberCount<DodgeEvent>());
        Assert.Equal(1, _events.SubscriberCount<EnemyAttackWindupEvent>());
    }

    [Fact]
    public void DamageEventPlaysTheLightImpactCuePitchedAndDistanceScaled()
    {
        int player = CreatePlayer(Vector2.Zero);
        int enemy = CreateEntity(new Vector2(450f, 0f));
        _audio.Update(0f);

        _events.Publish(new DamageDealtEvent(enemy, player, 10f, isCrit: false, new Vector2(-1f, 0f)));

        PlayCall call = Assert.Single(_output.Plays);
        Assert.Equal(AudioService.HitLightCue, call.Key);
        Assert.Equal(0.5f, call.Volume, precision: 3);
        Assert.Equal(AudioService.GetDamagePitch(10f) + AudioService.GetDistancePitch(450f, AudioService.DefaultHearingDistance), call.Pitch, precision: 3);
    }

    [Fact]
    public void HeavyAndCriticalDamageEventsPlayTheirDedicatedCues()
    {
        CreatePlayer(Vector2.Zero);
        _audio.Update(0f);

        _events.Publish(new DamageDealtEvent(1, 2, AudioService.HeavyHitThreshold, isCrit: false, Vector2.UnitX));
        _events.Publish(new DamageDealtEvent(1, 2, 5f, isCrit: true, Vector2.UnitX));

        Assert.Equal(2, _output.Plays.Count);
        Assert.Equal(AudioService.HitHeavyCue, _output.Plays[0].Key);
        Assert.Equal(AudioService.BackstabCriticalCue, _output.Plays[1].Key);
    }

    [Fact]
    public void BlockedHitPlaysBlockThudWhileParryAndEvadeDoNotDuplicateCues()
    {
        CreatePlayer(Vector2.Zero);
        _audio.Update(0f);

        _events.Publish(new HitDefendedEvent(0, 1, DefenseOutcome.Blocked));
        _events.Publish(new HitDefendedEvent(0, 1, DefenseOutcome.Evaded));

        PlayCall call = Assert.Single(_output.Plays);
        Assert.Equal(AudioService.BlockThudCue, call.Key);
    }

    [Fact]
    public void DodgeBackstepAndEnemyWindupAreCuedFromTheirEvents()
    {
        CreatePlayer(Vector2.Zero);
        _audio.Update(0f);

        _events.Publish(new DodgeEvent(0, Vector2.Zero));
        _events.Publish(new BackstepEvent(0, Vector2.Zero));
        _events.Publish(new EnemyAttackWindupEvent(7, Vector2.Zero));

        Assert.Equal(3, _output.Plays.Count);
        Assert.Equal(AudioService.DodgeCue, _output.Plays[0].Key);
        Assert.Equal(AudioService.BackstepCue, _output.Plays[1].Key);
        Assert.Equal(AudioService.EnemyAttackWindupCue, _output.Plays[2].Key);
    }

    [Fact]
    public void CueOutsideTheHearingDistanceIsSilent()
    {
        CreatePlayer(Vector2.Zero);
        int enemy = CreateEntity(new Vector2(AudioService.DefaultHearingDistance, 0f));
        _audio.Update(0f);

        _events.Publish(new DamageDealtEvent(enemy, enemy, 10f, isCrit: false, Vector2.UnitX));

        Assert.Empty(_output.Plays);
    }

    [Fact]
    public void MasterVolumeZeroMutesCues()
    {
        CreatePlayer(Vector2.Zero);
        int enemy = CreateEntity(new Vector2(10f, 0f));
        _audio.Update(0f);
        _audio.MasterVolume = 0f;

        _events.Publish(new DamageDealtEvent(enemy, enemy, 10f, isCrit: false, Vector2.UnitX));

        Assert.Empty(_output.Plays);
    }

    [Fact]
    public void DeathPickupAndParryEachPlayTheirCue()
    {
        int player = CreatePlayer(Vector2.Zero);
        _audio.Update(0f);

        _events.Publish(new EntityDiedEvent(player, player));
        _events.Publish(new ItemCollectedEvent(player, "GraveMoss", 1));
        _events.Publish(new HitDefendedEvent(player, player, DefenseOutcome.Parried));

        Assert.Equal(3, _output.Plays.Count);
        Assert.Equal(AudioService.DeathCue, _output.Plays[0].Key);
        Assert.Equal(AudioService.PickupCue, _output.Plays[1].Key);
        Assert.Equal(AudioService.ParryCue, _output.Plays[2].Key);
        Assert.All(_output.Plays, call => Assert.Equal(1f, call.Volume, precision: 3));
    }

    [Fact]
    public void ZoneEventStartsTheAmbientLoopAtZeroVolume()
    {
        _events.Publish(new ZoneChangedEvent("CursedWoods", "ambient_woods"));

        Assert.Equal("ambient_woods", _audio.AmbientKey);
        Assert.Equal(0f, _audio.AmbientVolume);
        (string key, float volume) start = Assert.Single(_output.StartedLoops);
        Assert.Equal("ambient_woods", start.key);
        Assert.Equal(0f, start.volume);
    }

    [Fact]
    public void AmbientLoopFadesInOverTheCrossfade()
    {
        _audio.SetZone("ambient_woods");

        _audio.Update(0.5f);
        Assert.Equal(0.5f, _audio.AmbientVolume, precision: 3);

        _audio.Update(0.5f);
        Assert.Equal(1f, _audio.AmbientVolume, precision: 3);
    }

    [Fact]
    public void ZoneChangeCrossfadesTheOldLoopOutAndStopsIt()
    {
        _audio.SetZone("ambient_woods");
        _audio.Update(1f);

        _audio.SetZone("ambient_swamp");

        Assert.Equal("ambient_woods", _audio.PreviousAmbientKey);
        Assert.Equal("ambient_swamp", _audio.AmbientKey);

        _audio.Update(0.5f);
        Assert.Equal(0.5f, _audio.AmbientVolume, precision: 3);
        Assert.Equal(0.5f, _audio.PreviousAmbientVolume, precision: 3);

        _audio.Update(0.5f);
        Assert.Equal(string.Empty, _audio.PreviousAmbientKey);
        Assert.Equal(0f, _audio.PreviousAmbientVolume);
        Assert.Equal(1f, _audio.AmbientVolume, precision: 3);
        Assert.Contains("ambient_woods", _output.StoppedLoops);
    }

    [Fact]
    public void EmptyZoneFadesEverythingToSilence()
    {
        _audio.SetZone("ambient_woods");
        _audio.Update(1f);

        _audio.SetZone(string.Empty);
        _audio.Update(1f);

        Assert.Equal(string.Empty, _audio.AmbientKey);
        Assert.Equal(0f, _audio.AmbientVolume);
        Assert.Equal(string.Empty, _audio.PreviousAmbientKey);
        Assert.Contains("ambient_woods", _output.StoppedLoops);
    }

    [Fact]
    public void SameZoneDoesNotRestartTheLoop()
    {
        _audio.SetZone("ambient_woods");
        _audio.SetZone("AMBIENT_WOODS");

        Assert.Single(_output.StartedLoops);
    }

    [Fact]
    public void ZeroCrossfadeSwitchesImmediately()
    {
        using FakeAudioOutput output = new();
        using AudioService audio = new(_entities, new EventBus(), output, crossfadeSeconds: 0f);

        audio.SetZone("ambient_camp");

        Assert.Equal(1f, audio.AmbientVolume);
        Assert.Equal("ambient_camp", audio.AmbientKey);
    }

    [Fact]
    public void MasterVolumeScalesLoopVolume()
    {
        _audio.MasterVolume = 0.5f;
        _audio.SetZone("ambient_camp");

        _audio.Update(1f);

        Assert.Equal(0.5f, _audio.AmbientVolume, precision: 3);
    }

    [Fact]
    public void FootstepCuesGetSmallRandomPitchVariation()
    {
        int player = CreatePlayer(Vector2.Zero);
        _audio.Update(0f);

        for (int i = 0; i < 64; i++)
        {
            _events.Publish(new FootstepEvent(player, Vector2.Zero, "sfx_step_camp"));
        }

        Assert.Equal(64, _output.Plays.Count);
        bool sawLow = false;
        bool sawHigh = false;

        foreach (PlayCall call in _output.Plays)
        {
            Assert.Equal("sfx_step_camp", call.Key);
            Assert.Equal(1f, call.Volume, precision: 3);
            Assert.InRange(call.Pitch, -AudioService.FootstepPitchVariation - 0.0001f, AudioService.FootstepPitchVariation + 0.0001f);
            sawLow |= call.Pitch < 0f;
            sawHigh |= call.Pitch > 0f;
        }

        Assert.True(sawLow && sawHigh, "Footstep pitch variation should span both sides of zero.");
    }

    [Fact]
    public void DisposeUnsubscribesAndStopsLoops()
    {
        CreatePlayer(Vector2.Zero);
        _audio.SetZone("ambient_woods");

        _audio.Dispose();

        Assert.Equal(0, _events.SubscriberCount<DamageDealtEvent>());
        Assert.Equal(0, _events.SubscriberCount<DreadThresholdChangedEvent>());
        Assert.Equal(0, _events.SubscriberCount<PhantomSoundEvent>());
        Assert.Equal(0, _events.SubscriberCount<ZoneChangedEvent>());
        Assert.Equal(0, _events.SubscriberCount<DodgeEvent>());
        Assert.Equal(0, _events.SubscriberCount<EnemyAttackWindupEvent>());
        Assert.True(_output.Disposed);

        _events.Publish(new DamageDealtEvent(0, 0, 10f, isCrit: false, Vector2.UnitX));
        Assert.Empty(_output.Plays);
    }

    [Fact]
    public void DreadWorseningPlaysTheWarningCueForTheNewBand()
    {
        int player = CreatePlayer(Vector2.Zero);
        _audio.Update(0f);

        _events.Publish(new DreadThresholdChangedEvent(player, Vector2.Zero, DreadThreshold.Composed, DreadThreshold.Rattled));
        _events.Publish(new DreadThresholdChangedEvent(player, Vector2.Zero, DreadThreshold.Rattled, DreadThreshold.Terrified));
        _events.Publish(new DreadThresholdChangedEvent(player, Vector2.Zero, DreadThreshold.Composed, DreadThreshold.Terrified));

        Assert.Equal(3, _output.Plays.Count);
        Assert.Equal(AudioService.DreadRattledCue, _output.Plays[0].Key);
        Assert.Equal(AudioService.DreadTerrifiedCue, _output.Plays[1].Key);
        Assert.Equal(AudioService.DreadTerrifiedCue, _output.Plays[2].Key);
        Assert.All(_output.Plays, call => Assert.Equal(1f, call.Volume, precision: 3));
    }

    [Fact]
    public void DreadImprovingOrStayingStaysSilent()
    {
        int player = CreatePlayer(Vector2.Zero);
        _audio.Update(0f);

        _events.Publish(new DreadThresholdChangedEvent(player, Vector2.Zero, DreadThreshold.Terrified, DreadThreshold.Rattled));
        _events.Publish(new DreadThresholdChangedEvent(player, Vector2.Zero, DreadThreshold.Rattled, DreadThreshold.Composed));
        _events.Publish(new DreadThresholdChangedEvent(player, Vector2.Zero, DreadThreshold.Rattled, DreadThreshold.Rattled));

        Assert.Empty(_output.Plays);
    }

    [Fact]
    public void DreadWarningRespectsMasterVolume()
    {
        int player = CreatePlayer(Vector2.Zero);
        _audio.Update(0f);
        _audio.MasterVolume = 0f;

        _events.Publish(new DreadThresholdChangedEvent(player, Vector2.Zero, DreadThreshold.Composed, DreadThreshold.Rattled));

        Assert.Empty(_output.Plays);
    }

    [Theory]
    [InlineData(-10f, 0f)]
    [InlineData(0f, 0f)]
    [InlineData(49.9f, 0f)]
    [InlineData(50f, 0f)]
    [InlineData(75f, 0.325f)]
    [InlineData(100f, 0.65f)]
    [InlineData(150f, 0.65f)]
    public void DreadPulseVolumeCurveRisesFrom50To65At100(float dread, float expected)
    {
        Assert.Equal(expected, AudioService.GetDreadPulseVolume(dread), precision: 3);
    }

    [Fact]
    public void DreadPulseStartsAbove50AndScalesToTheCurveAndSettings()
    {
        int player = CreateDreadPlayer(100f, lanternLit: false, out StatsComponent stats);
        _audio.MasterVolume = 0.5f;
        _audio.SfxVolume = 0.5f;

        _audio.Update(1f);

        Assert.True(_audio.IsDreadPulseActive);
        Assert.Contains(_output.StartedLoops, loop => loop.key == AudioService.DreadPulseCue);
        Assert.Equal(0.65f * 0.25f, _audio.DreadPulseVolume, precision: 3);
        Assert.Equal(_audio.DreadPulseVolume, _output.LoopVolumes[^1].volume, precision: 3);
    }

    [Fact]
    public void DreadPulseStaysSilentBelow50()
    {
        CreateDreadPlayer(49f, lanternLit: false, out StatsComponent stats);

        _audio.Update(1f);

        Assert.False(_audio.IsDreadPulseActive);
        Assert.Equal(0f, _audio.DreadPulseVolume);
        Assert.DoesNotContain(_output.StartedLoops, loop => loop.key == AudioService.DreadPulseCue);
    }

    [Fact]
    public void LightingTheLanternCutsTheDreadPulseAtOnce()
    {
        CreateDreadPlayer(100f, lanternLit: false, out StatsComponent stats);
        _audio.Update(1f);
        Assert.True(_audio.IsDreadPulseActive);

        _events.Publish(new DreadThresholdChangedEvent(0, Vector2.Zero, DreadThreshold.Terrified, DreadThreshold.Terrified));
        SetLanternLit(lanternLit: true);
        _audio.Update(0.01f);

        Assert.False(_audio.IsDreadPulseActive);
        Assert.Equal(0f, _audio.DreadPulseVolume);
        Assert.Contains(AudioService.DreadPulseCue, _output.StoppedLoops);
    }

    [Fact]
    public void RestingAtCampfireCutsAndSuppressesTheDreadPulse()
    {
        CreateDreadPlayer(100f, lanternLit: false, out StatsComponent stats);
        _audio.Update(1f);
        Assert.True(_audio.IsDreadPulseActive);

        _events.Publish(new CampfireRestedEvent(0, 0, Vector2.Zero, false));

        Assert.False(_audio.IsDreadPulseActive);
        Assert.Equal(0f, _audio.DreadPulseVolume);
        Assert.Contains(AudioService.DreadPulseCue, _output.StoppedLoops);

        _audio.Update(0.01f);
        Assert.False(_audio.IsDreadPulseActive);

        SetDread(0f);
        _audio.Update(0.01f);
        SetDread(75f);
        _audio.Update(1f);
        Assert.True(_audio.IsDreadPulseActive);
    }

    [Fact]
    public void DreadPulseTickAllocatesNothing()
    {
        CreateDreadPlayer(100f, lanternLit: false, out StatsComponent stats);
        CountingAudioOutput output = new();
        using AudioService audio = new(_entities, _events, output, crossfadeSeconds: 1f);
        _audio.Dispose();

        for (int i = 0; i < 10; i++)
        {
            audio.Update(0.016f);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();

        for (int i = 0; i < 200; i++)
        {
            audio.Update(0.016f);
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, allocated);
        Assert.True(audio.DreadPulseVolume > 0f);
    }

    [Fact]
    public void ManifestShipsTheDreadPulseLoop()
    {
        AssetManifest manifest = AssetManifest.LoadFromDirectory(Path.Combine(
            AppContext.BaseDirectory,
            DataLoader.DataDirectoryName,
            AssetManifest.AssetsFolderName));

        Assert.True(manifest.TryGet(AudioService.DreadPulseCue, out AssetEntry entry));
        Assert.Equal("Audio/sfx_dread_pulse.wav", entry.Path.Replace('\\', '/'));
    }

    [Theory]
    [InlineData(0f, 900f, 1f)]
    [InlineData(450f, 900f, 0.5f)]
    [InlineData(900f, 900f, 0f)]
    [InlineData(2000f, 900f, 0f)]
    [InlineData(10f, 0f, 0f)]
    public void DistanceVolumeFallsOffLinearly(float distance, float maxDistance, float expected)
    {
        Assert.Equal(expected, AudioService.GetDistanceVolume(distance, maxDistance), precision: 3);
    }

    [Fact]
    public void DistancePitchDropsWithDistanceAndStaysInRange()
    {
        Assert.Equal(0f, AudioService.GetDistancePitch(0f, 900f), precision: 3);
        Assert.Equal(-AudioService.DefaultPitchRange, AudioService.GetDistancePitch(900f, 900f), precision: 3);
        Assert.Equal(0f, AudioService.GetDistancePitch(10f, 0f), precision: 3);

        float pitch = AudioService.GetDistancePitch(10_000f, 900f);
        Assert.InRange(pitch, -1f, 1f);
    }

    [Theory]
    [InlineData(0f, 0f)]
    [InlineData(100f, -0.2f)]
    [InlineData(400f, -0.2f)]
    public void DamagePitchNeverGoesBelowTheFloor(float amount, float expected)
    {
        Assert.Equal(expected, AudioService.GetDamagePitch(amount), precision: 3);
    }

    [Theory]
    [InlineData(true, true, 0f, MusicLayer.Boss)]
    [InlineData(true, false, 100f, MusicLayer.Boss)]
    [InlineData(false, true, 100f, MusicLayer.Combat)]
    [InlineData(false, false, 100f, MusicLayer.Dread)]
    [InlineData(false, false, 50f, MusicLayer.Explore)]
    [InlineData(false, false, 0f, MusicLayer.Explore)]
    public void SelectMusicLayerFollowsPriority(bool bossActive, bool combatActive, float dread, MusicLayer expected)
    {
        Assert.Equal(expected, AudioService.SelectMusicLayer(bossActive, combatActive, dread));
    }

    [Theory]
    [InlineData(0f, 0f)]
    [InlineData(49.9f, 0f)]
    [InlineData(50f, 0f)]
    [InlineData(75f, 0.5f)]
    [InlineData(100f, 1f)]
    [InlineData(150f, 1f)]
    public void DreadMusicWeightRisesFrom50To100(float dread, float expected)
    {
        Assert.Equal(expected, AudioService.GetDreadMusicWeight(dread), precision: 3);
    }

    [Fact]
    public void CrossfadeStepMovesLinearlyTowardTarget()
    {
        Assert.Equal(0.5f, AudioService.StepCrossfade(0f, 1f, 0.5f, 1f), precision: 3);
        Assert.Equal(0.25f, AudioService.StepCrossfade(0.5f, 0f, 0.25f, 1f), precision: 3);
        Assert.Equal(1f, AudioService.StepCrossfade(0.9f, 1f, 0.5f, 1f), precision: 3);
        Assert.Equal(1f, AudioService.StepCrossfade(0f, 1f, 0.016f, 0f), precision: 3);
        Assert.Equal(0f, AudioService.StepCrossfade(0f, 0f, -1f, 1f), precision: 3);
    }

    [Fact]
    public void UpdateStartsTheExploreLayerByDefault()
    {
        CreatePlayer(Vector2.Zero);

        _audio.Update(1f);

        Assert.Equal(MusicLayer.Explore, _audio.ActiveMusicLayer);
        Assert.Equal(1f, _audio.ExploreMusicVolume, precision: 3);
        Assert.Equal(0f, _audio.CombatMusicVolume);
        Assert.Contains(_output.StartedLoops, loop => loop.key == AudioService.MusicExploreKey);
    }

    [Fact]
    public void AggroEnemyRaisesCombatLayerAndFadesExploreOut()
    {
        CreatePlayer(Vector2.Zero);
        CreateEnemy(new Vector2(800f, 0f), AIState.Chase, Faction.HostileBeast);

        _audio.Update(0.5f);

        Assert.Equal(MusicLayer.Combat, _audio.ActiveMusicLayer);
        Assert.Equal(0.5f, _audio.CombatMusicVolume, precision: 3);
        Assert.Equal(0f, _audio.ExploreMusicVolume, precision: 3);

        _audio.Update(0.5f);

        Assert.Equal(1f, _audio.CombatMusicVolume, precision: 3);
    }

    [Fact]
    public void HostileProximityAloneCountsAsCombat()
    {
        CreatePlayer(Vector2.Zero);
        CreateEnemy(new Vector2(AudioService.CombatProximityDistance - 10f, 0f), AIState.Patrol, Faction.HostileMonster);

        _audio.Update(1f);

        Assert.Equal(MusicLayer.Combat, _audio.ActiveMusicLayer);
        Assert.Equal(1f, _audio.CombatMusicVolume, precision: 3);
    }

    [Fact]
    public void DistantIdleEnemyAndNeutralNpcStayInExplore()
    {
        CreatePlayer(Vector2.Zero);
        CreateEnemy(new Vector2(AudioService.CombatProximityDistance + 50f, 0f), AIState.Patrol, Faction.HostileBeast);
        CreateEnemy(new Vector2(10f, 0f), AIState.Patrol, Faction.NeutralNPC);

        _audio.Update(1f);

        Assert.Equal(MusicLayer.Explore, _audio.ActiveMusicLayer);
        Assert.Equal(1f, _audio.ExploreMusicVolume, precision: 3);
        Assert.Equal(0f, _audio.CombatMusicVolume);
    }

    [Fact]
    public void BossEncounterOverridesCombatLayer()
    {
        CreatePlayer(Vector2.Zero);
        CreateEnemy(new Vector2(20f, 0f), AIState.Chase, Faction.HostileMonster);
        int boss = _entities.CreateEntity();
        _entities.AddComponent(boss, new TransformComponent(new Vector2(50f, 0f)));
        _entities.AddComponent(boss, new StatsComponent { CurrentHealth = 120f, MaxHealth = 120f });
        _entities.AddComponent(boss, new BossComponent());

        _audio.Update(1f);

        Assert.Equal(MusicLayer.Boss, _audio.ActiveMusicLayer);
        Assert.Equal(1f, _audio.BossMusicVolume, precision: 3);
        Assert.Equal(0f, _audio.CombatMusicVolume);
    }

    [Fact]
    public void DreadLayerRisesWithDreadWhileNotInCombat()
    {
        CreateDreadPlayer(75f, lanternLit: false, out StatsComponent stats);

        _audio.Update(1f);

        Assert.Equal(MusicLayer.Dread, _audio.ActiveMusicLayer);
        Assert.Equal(0.5f, _audio.DreadMusicVolume, precision: 3);
        Assert.Equal(0.5f, _audio.ExploreMusicVolume, precision: 3);
    }

    [Fact]
    public void CampfireRestCutsMusicAndRespawnReturnsToExplore()
    {
        int player = CreatePlayer(Vector2.Zero);
        _audio.Update(1f);
        Assert.Equal(1f, _audio.ExploreMusicVolume, precision: 3);

        _events.Publish(new CampfireRestedEvent(0, player, Vector2.Zero, false));

        Assert.True(_audio.IsMusicSilenced);
        Assert.Equal(0f, _audio.ExploreMusicVolume);
        Assert.Contains(AudioService.MusicExploreKey, _output.StoppedLoops);

        _events.Publish(new PlayerRespawnedEvent(player, 0, Vector2.Zero));
        _audio.Update(0f);

        Assert.False(_audio.IsMusicSilenced);
        Assert.Equal(1f, _audio.ExploreMusicVolume, precision: 3);
    }

    [Fact]
    public void PlayerDeathMutesMusicImmediately()
    {
        int player = CreatePlayer(Vector2.Zero);
        _audio.Update(1f);

        _events.Publish(new PlayerDiedEvent(player, 0, 0, Vector2.Zero));

        Assert.True(_audio.IsMusicSilenced);
        Assert.Equal(0f, _audio.ExploreMusicVolume);
        Assert.Equal(0f, _audio.CombatMusicVolume);
        Assert.Contains(AudioService.MusicExploreKey, _output.StoppedLoops);
    }

    [Fact]
    public void ZoneTransitionResetsMusicToExploreImmediately()
    {
        CreatePlayer(Vector2.Zero);
        CreateEnemy(new Vector2(20f, 0f), AIState.Chase, Faction.HostileBeast);
        _audio.Update(1f);
        Assert.Equal(1f, _audio.CombatMusicVolume, precision: 3);

        SetEntityHealth(1, 0f);
        _events.Publish(new ZoneChangedEvent("CursedWoods", "ambient_woods"));
        _audio.Update(0f);

        Assert.Equal(MusicLayer.Explore, _audio.ActiveMusicLayer);
        Assert.Equal(1f, _audio.ExploreMusicVolume, precision: 3);
        Assert.Equal(0f, _audio.CombatMusicVolume);
        Assert.Contains(AudioService.MusicCombatKey, _output.StoppedLoops);
    }

    [Fact]
    public void AmbientVolumeGainScalesMusicLayers()
    {
        CreatePlayer(Vector2.Zero);
        _audio.MasterVolume = 0.5f;
        _audio.AmbientVolumeGain = 0.25f;

        _audio.Update(1f);

        Assert.Equal(0.125f, _audio.ExploreMusicVolume, precision: 3);
        Assert.Contains(
            _output.StartedLoops,
            loop => loop.key == AudioService.MusicExploreKey && MathF.Abs(loop.volume - 0.125f) < 0.001f);
    }

    [Fact]
    public void MusicStateTickAllocatesNothing()
    {
        CreatePlayer(Vector2.Zero);
        CreateEnemy(new Vector2(40f, 0f), AIState.Chase, Faction.HostileBeast);
        CountingAudioOutput output = new();
        using AudioService audio = new(_entities, _events, output, crossfadeSeconds: 1f);
        _audio.Dispose();

        for (int i = 0; i < 10; i++)
        {
            audio.Update(0.016f);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();

        for (int i = 0; i < 200; i++)
        {
            audio.Update(0.016f);
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, allocated);
        Assert.True(audio.CombatMusicVolume > 0f);
    }

    [Theory]
    [InlineData(AudioService.MusicExploreKey, "Audio/bgm_explore.ogg")]
    [InlineData(AudioService.MusicCombatKey, "Audio/bgm_combat.ogg")]
    [InlineData(AudioService.MusicDreadKey, "Audio/bgm_dread.ogg")]
    [InlineData(AudioService.MusicBossKey, "Audio/bgm_boss.ogg")]
    public void ManifestShipsTheFourMusicLayers(string key, string expectedPath)
    {
        AssetManifest manifest = AssetManifest.LoadFromDirectory(Path.Combine(
            AppContext.BaseDirectory,
            DataLoader.DataDirectoryName,
            AssetManifest.AssetsFolderName));

        Assert.True(manifest.TryGet(key, out AssetEntry entry));
        Assert.Equal(expectedPath, entry.Path.Replace('\\', '/'));

        string file = Path.Combine(
            AssetManager.GetDefaultRawContentDirectory(),
            entry.Path.Replace('/', Path.DirectorySeparatorChar));
        Assert.True(File.Exists(file), $"Generated music file for '{key}' is missing: {file}");
        Assert.True(new FileInfo(file).Length > 0);
    }

    private int CreateEnemy(Vector2 position, AIState state, Faction faction)
    {
        int enemy = CreateEntity(position);
        _entities.AddComponent(enemy, new StatsComponent { CurrentHealth = 10f, MaxHealth = 10f });
        _entities.AddComponent(enemy, new FactionComponent(faction));
        _entities.AddComponent(enemy, new AIComponent { State = state });
        return enemy;
    }

    private int CreatePlayer(Vector2 position)
    {
        int player = _entities.CreateEntity();
        _entities.AddComponent(player, new TransformComponent(position));
        _entities.AddComponent(player, new PlayerTagComponent());
        return player;
    }

    private int CreateEntity(Vector2 position)
    {
        int entity = _entities.CreateEntity();
        _entities.AddComponent(entity, new TransformComponent(position));
        return entity;
    }

    private int CreateDreadPlayer(float dread, bool lanternLit, out StatsComponent stats)
    {
        int player = CreatePlayer(Vector2.Zero);
        stats = new StatsComponent { CurrentDread = dread };
        _entities.AddComponent(player, stats);
        _entities.AddComponent(player, new StealthComponent(lanternLit));
        return player;
    }

    private void SetEntityHealth(int entity, float health)
    {
        ComponentPool<StatsComponent> stats = _entities.GetPool<StatsComponent>();

        if (stats.TryGet(entity, out StatsComponent component))
        {
            component.CurrentHealth = health;
            stats.Get(entity) = component;
        }
    }

    private void SetDread(float dread)
    {
        ComponentPool<StatsComponent> stats = _entities.GetPool<StatsComponent>();
        ReadOnlySpan<int> entities = stats.Entities;

        for (int i = 0; i < entities.Length; i++)
        {
            ref StatsComponent component = ref stats.Get(entities[i]);
            component.CurrentDread = dread;
        }
    }

    private void SetLanternLit(bool lanternLit)
    {
        ComponentPool<StealthComponent> stealths = _entities.GetPool<StealthComponent>();
        ReadOnlySpan<int> entities = stealths.Entities;

        for (int i = 0; i < entities.Length; i++)
        {
            ref StealthComponent stealth = ref stealths.Get(entities[i]);
            stealth.IsLanternLit = lanternLit;
        }
    }

    [Fact]
    public void CombatFeedbackEventDispatchAllocatesNothing()
    {
        CreatePlayer(Vector2.Zero);
        CountingAudioOutput output = new();
        using AudioService audio = new(_entities, _events, output, crossfadeSeconds: 1f);
        _audio.Dispose();

        for (int i = 0; i < 10; i++)
        {
            PublishCombatFeedback();
        }

        int playsBefore = output.PlayCount;
        long before = GC.GetAllocatedBytesForCurrentThread();

        for (int i = 0; i < 100; i++)
        {
            PublishCombatFeedback();
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, allocated);
        Assert.True(output.PlayCount - playsBefore >= 500);
    }

    private void PublishCombatFeedback()
    {
        _events.Publish(new DamageDealtEvent(0, 1, 10f, isCrit: false, Vector2.UnitX));
        _events.Publish(new DamageDealtEvent(0, 1, 25f, isCrit: false, Vector2.UnitX));
        _events.Publish(new DamageDealtEvent(0, 1, 5f, isCrit: true, Vector2.UnitX));
        _events.Publish(new HitDefendedEvent(0, 1, DefenseOutcome.Blocked));
        _events.Publish(new DodgeEvent(0, Vector2.Zero));
        _events.Publish(new BackstepEvent(0, Vector2.Zero));
        _events.Publish(new EnemyAttackWindupEvent(1, Vector2.UnitX));
    }

    private sealed class CountingAudioOutput : IAudioOutput
    {
        public int PlayCount { get; private set; }

        public void Play(string key, float volume, float pitch)
        {
            PlayCount++;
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

    private readonly record struct PlayCall(string Key, float Volume, float Pitch);

    private sealed class FakeAudioOutput : IAudioOutput
    {
        public List<PlayCall> Plays { get; } = new();

        public List<(string key, float volume)> StartedLoops { get; } = new();

        public List<string> StoppedLoops { get; } = new();

        public List<(string key, float volume)> LoopVolumes { get; } = new();

        public bool Disposed { get; private set; }

        public void Play(string key, float volume, float pitch)
        {
            Plays.Add(new PlayCall(key, volume, pitch));
        }

        public void StartLoop(string key, float volume)
        {
            StartedLoops.Add((key, volume));
        }

        public void SetLoopVolume(string key, float volume)
        {
            LoopVolumes.Add((key, volume));
        }

        public void StopLoop(string key)
        {
            StoppedLoops.Add(key);
        }

        public void StopAll()
        {
        }

        public void Dispose()
        {
            Disposed = true;
        }
    }
}
