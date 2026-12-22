using Vaelmoor.Services;
using Vaelmoor.Systems;
using Xunit;

namespace Vaelmoor.Tests.Services;

public sealed class CombatTuningLoaderTests
{
    [Fact]
    public void ShippedCombatJsonMatchesTheBaselineConstants()
    {
        List<string> warnings = new();
        CombatConfig config = DataLoader.LoadCombatConfig(warnings.Add);

        Assert.Empty(warnings);

        Assert.Equal(ActionStateSystem.InputBufferWindow, config.Action.InputBufferWindow);
        Assert.Equal(ActionStateSystem.AttackStaminaCost, config.Action.AttackStaminaCost);
        Assert.Equal(ActionStateSystem.DodgeStaminaCost, config.Action.DodgeStaminaCost);
        Assert.Equal(ActionStateSystem.AttackWindupDuration, config.Action.AttackWindupDuration);
        Assert.Equal(ActionStateSystem.AttackActiveDuration, config.Action.AttackActiveDuration);
        Assert.Equal(ActionStateSystem.AttackRecoveryDuration, config.Action.AttackRecoveryDuration);
        Assert.Equal(ActionStateSystem.DodgeWindupDuration, config.Action.DodgeWindupDuration);
        Assert.Equal(ActionStateSystem.DodgeActiveDuration, config.Action.DodgeActiveDuration);
        Assert.Equal(ActionStateSystem.DodgeRecoveryDuration, config.Action.DodgeRecoveryDuration);
        Assert.Equal(ActionStateSystem.BackstepStaminaCost, config.Action.BackstepStaminaCost);
        Assert.Equal(ActionStateSystem.BackstepDistance, config.Action.BackstepDistance);
        Assert.Equal(ActionStateSystem.BackstepWindupDuration, config.Action.BackstepWindupDuration);
        Assert.Equal(ActionStateSystem.BackstepActiveDuration, config.Action.BackstepActiveDuration);
        Assert.Equal(ActionStateSystem.BackstepRecoveryDuration, config.Action.BackstepRecoveryDuration);
        Assert.Equal(ActionStateSystem.MinimumAttackWindupDuration, config.Action.MinimumAttackWindupDuration);

        Assert.Equal(MeleeCombatSystem.ConeDotThreshold, config.Melee.ConeDotThreshold);
        Assert.Equal(MeleeCombatSystem.BackstabFacingDotThreshold, config.Melee.BackstabFacingDotThreshold);
        Assert.Equal(MeleeCombatSystem.BackstabMultiplier, config.Melee.BackstabMultiplier);
        Assert.Equal(MeleeCombatSystem.DefaultWeaponRange, config.Melee.DefaultWeaponRange);
        Assert.Equal(MeleeCombatSystem.DefaultKnockbackForce, config.Melee.DefaultKnockbackForce);
        Assert.Equal(MeleeCombatSystem.DefaultBaseDamage, config.Melee.DefaultBaseDamage);
        Assert.Equal(MeleeCombatSystem.DefaultStrengthDamageScale, config.Melee.DefaultStrengthDamageScale);
        Assert.Equal(MeleeCombatSystem.DefaultDexterityDamageScale, config.Melee.DefaultDexterityDamageScale);
        Assert.Equal(MeleeCombatSystem.MinimumLandedDamage, config.Melee.MinimumLandedDamage);
        Assert.Equal(MeleeCombatSystem.HitstopDuration, config.Melee.HitstopDuration);
        Assert.Equal(MeleeCombatSystem.CameraShakeIntensity, config.Melee.CameraShakeIntensity);
        Assert.Equal(MeleeCombatSystem.CameraShakeDuration, config.Melee.CameraShakeDuration);
        Assert.Equal(MeleeCombatSystem.GuardDamageMultiplier, config.Melee.GuardDamageMultiplier);
        Assert.Equal(MeleeCombatSystem.GuardRecoilForce, config.Melee.GuardRecoilForce);
        Assert.Equal(MeleeCombatSystem.VenomEdgeDuration, config.Melee.VenomEdgeDuration);
        Assert.Equal(MeleeCombatSystem.VenomEdgeDamageRank1, config.Melee.VenomEdgeDamageRank1);
        Assert.Equal(MeleeCombatSystem.VenomEdgeDamageRank2, config.Melee.VenomEdgeDamageRank2);

        Assert.Equal(DefenseSystem.FrontalBlockDotThreshold, config.Defense.FrontalBlockDotThreshold);
        Assert.Equal(DefenseSystem.BlockedDamageMultiplier, config.Defense.BlockedDamageMultiplier);
        Assert.Equal(DefenseSystem.BlockStaminaCost, config.Defense.BlockStaminaCost);
        Assert.Equal(DefenseSystem.ParryWindow, config.Defense.ParryWindow);
        Assert.Equal(DefenseSystem.ParryStaggerDuration, config.Defense.ParryStaggerDuration);
        Assert.Equal(DefenseSystem.StaminaBreakStaggerDuration, config.Defense.StaminaBreakStaggerDuration);
        Assert.Equal(DefenseSystem.ShadowstepDistance, config.Defense.ShadowstepDistance);
        Assert.Equal(DefenseSystem.ShadowstepRange, config.Defense.ShadowstepRange);
        Assert.Equal(DefenseSystem.ShadowstepStaminaCost, config.Defense.ShadowstepStaminaCost);
        Assert.Equal(DefenseSystem.ShadowstepInvulnerability, config.Defense.ShadowstepInvulnerability);
        Assert.Equal(DefenseSystem.SnapShotInvulnerability, config.Defense.SnapShotInvulnerability);
        Assert.Equal(DefenseSystem.SnapShotRange, config.Defense.SnapShotRange);
        Assert.Equal(DefenseSystem.SnapShotConeDotThreshold, config.Defense.SnapShotConeDotThreshold);
        Assert.Equal(DefenseSystem.SnapShotDamage, config.Defense.SnapShotDamage);
        Assert.Equal(DefenseSystem.SnapShotSlowFactor, config.Defense.SnapShotSlowFactor);
        Assert.Equal(DefenseSystem.SnapShotSlowDuration, config.Defense.SnapShotSlowDuration);
        Assert.Equal(DefenseSystem.GuardBreakThreshold, config.Defense.GuardBreakThreshold);
        Assert.Equal(DefenseSystem.GuardBreakGainPerHit, config.Defense.GuardBreakGainPerHit);
        Assert.Equal(DefenseSystem.GuardBreakFlatGain, config.Defense.GuardBreakFlatGain);
        Assert.Equal(DefenseSystem.GuardBreakDecayPerSecond, config.Defense.GuardBreakDecayPerSecond);
        Assert.Equal(DefenseSystem.PostAttackGuardDrop, config.Defense.PostAttackGuardDrop);
        Assert.Equal(DefenseSystem.GuardBreakStaggerDuration, config.Defense.GuardBreakStaggerDuration);
        Assert.Equal(DefenseSystem.GuardArcDotThreshold, config.Defense.GuardArcDotThreshold);
        Assert.Equal(DefenseSystem.ShieldBashDamageRank1, config.Defense.ShieldBashDamageRank1);
        Assert.Equal(DefenseSystem.ShieldBashDamageRank2, config.Defense.ShieldBashDamageRank2);
        Assert.Equal(DefenseSystem.ShieldBashKnockbackForce, config.Defense.ShieldBashKnockbackForce);
        Assert.Equal(DefenseSystem.LanternWardRadius, config.Defense.LanternWardRadius);
        Assert.Equal(DefenseSystem.LanternWardSlowMultiplier, config.Defense.LanternWardSlowMultiplier);
        Assert.Equal(DefenseSystem.LanternWardSlowDuration, config.Defense.LanternWardSlowDuration);
        Assert.Equal(DefenseSystem.IronResolveReductionRank1, config.Defense.IronResolveReductionRank1);
        Assert.Equal(DefenseSystem.IronResolveReductionRank2, config.Defense.IronResolveReductionRank2);
        Assert.Equal(DefenseSystem.ShadowVeilDurationRank1, config.Defense.ShadowVeilDurationRank1);
        Assert.Equal(DefenseSystem.ShadowVeilDurationRank2, config.Defense.ShadowVeilDurationRank2);

        Assert.Equal(ProjectileSystem.AimAssistDotThreshold, config.Projectile.AimAssistDotThreshold);
        Assert.Equal(ProjectileSystem.MuzzleOffset, config.Projectile.MuzzleOffset);
        Assert.Equal(ProjectileSystem.ProjectileColliderSize, config.Projectile.ProjectileColliderSize);
        Assert.Equal(ProjectileSystem.DefaultBodyRadius, config.Projectile.DefaultBodyRadius);
        Assert.Equal(ProjectileSystem.SnapShotRange, config.Projectile.SnapShotRange);
        Assert.Equal(ProjectileSystem.SilveredTipsIgnoreRank1, config.Projectile.SilveredTipsIgnoreRank1);
        Assert.Equal(ProjectileSystem.SilveredTipsIgnoreRank2, config.Projectile.SilveredTipsIgnoreRank2);
        Assert.Equal(ProjectileSystem.PinnedDownDurationRank1, config.Projectile.PinnedDownDurationRank1);
        Assert.Equal(ProjectileSystem.PinnedDownDurationRank2, config.Projectile.PinnedDownDurationRank2);
    }

    [Fact]
    public void CachedProviderReturnsTheSameImmutableInstance()
    {
        Assert.Same(DataLoader.CombatDefaults, DataLoader.CombatDefaults);
        Assert.Same(DataLoader.CombatDefaults, DataLoader.CombatTuningDefaults);
        Assert.Same(DataLoader.CombatDefaults, CombatTuningService.Current);
    }

    [Fact]
    public void MissingFileFallsBackToDefaultsWithWarning()
    {
        using TempDirectory directory = new();
        List<string> warnings = new();

        CombatConfig config = DataLoader.LoadCombatConfig(directory.Path, warnings.Add);

        Assert.NotEmpty(warnings);
        Assert.Contains("not found", warnings[0], StringComparison.OrdinalIgnoreCase);
        Assert.Equal(ActionStateSystem.AttackWindupDuration, config.Action.AttackWindupDuration);
        Assert.Equal(MeleeCombatSystem.BackstabMultiplier, config.Melee.BackstabMultiplier);
        Assert.Equal(DefenseSystem.ParryWindow, config.Defense.ParryWindow);
        Assert.Equal(ProjectileSystem.MuzzleOffset, config.Projectile.MuzzleOffset);
    }

    [Fact]
    public void InvalidJsonFallsBackToDefaultsWithWarning()
    {
        using TempDirectory directory = new();
        File.WriteAllText(Path.Combine(directory.Path, DataLoader.CombatFileName), "{ not valid json");
        List<string> warnings = new();

        CombatConfig config = DataLoader.LoadCombatConfig(directory.Path, warnings.Add);

        Assert.NotEmpty(warnings);
        Assert.Contains("invalid JSON", warnings[0], StringComparison.OrdinalIgnoreCase);
        Assert.Equal(ActionStateSystem.AttackRecoveryDuration, config.Action.AttackRecoveryDuration);
        Assert.Equal(DefenseSystem.BlockStaminaCost, config.Defense.BlockStaminaCost);
    }

    [Fact]
    public void PartialFileOverridesOnlyTheProvidedFields()
    {
        using TempDirectory directory = new();
        File.WriteAllText(
            Path.Combine(directory.Path, DataLoader.CombatFileName),
            """
            {
              "action": { "attackWindupDuration": 0.33, "attackStaminaCost": 7.5 },
              "melee": { "backstabMultiplier": 2.25 },
              "defense": { "parryWindow": 0.09 }
            }
            """);
        List<string> warnings = new();

        CombatConfig config = DataLoader.LoadCombatConfig(directory.Path, warnings.Add);

        Assert.Empty(warnings);
        Assert.Equal(0.33f, config.Action.AttackWindupDuration, 4);
        Assert.Equal(7.5f, config.Action.AttackStaminaCost, 4);
        Assert.Equal(ActionStateSystem.InputBufferWindow, config.Action.InputBufferWindow);
        Assert.Equal(2.25f, config.Melee.BackstabMultiplier, 4);
        Assert.Equal(MeleeCombatSystem.DefaultBaseDamage, config.Melee.DefaultBaseDamage);
        Assert.Equal(0.09f, config.Defense.ParryWindow, 4);
        Assert.Equal(DefenseSystem.BlockedDamageMultiplier, config.Defense.BlockedDamageMultiplier);
        Assert.Equal(ProjectileSystem.ProjectileColliderSize, config.Projectile.ProjectileColliderSize);
    }

    [Fact]
    public void OutOfRangeValuesAreClampedWithWarnings()
    {
        using TempDirectory directory = new();
        File.WriteAllText(
            Path.Combine(directory.Path, DataLoader.CombatFileName),
            """
            {
              "action": {
                "inputBufferWindow": -1,
                "attackStaminaCost": 5000,
                "attackWindupDuration": -0.5
              },
              "melee": {
                "coneDotThreshold": 5,
                "backstabFacingDotThreshold": -5,
                "hitstopDuration": 9
              },
              "defense": {
                "blockedDamageMultiplier": 2,
                "blockStaminaCost": -3
              },
              "projectile": {
                "projectileColliderSize": 0,
                "muzzleOffset": 10000,
                "aimAssistDotThreshold": 4
              }
            }
            """);
        List<string> warnings = new();

        CombatConfig config = DataLoader.LoadCombatConfig(directory.Path, warnings.Add);

        Assert.Equal(0f, config.Action.InputBufferWindow);
        Assert.Equal(1000f, config.Action.AttackStaminaCost);
        Assert.Equal(0f, config.Action.AttackWindupDuration);
        Assert.Equal(1f, config.Melee.ConeDotThreshold);
        Assert.Equal(-1f, config.Melee.BackstabFacingDotThreshold);
        Assert.Equal(1f, config.Melee.HitstopDuration);
        Assert.Equal(1f, config.Defense.BlockedDamageMultiplier);
        Assert.Equal(0f, config.Defense.BlockStaminaCost);
        Assert.Equal(1, config.Projectile.ProjectileColliderSize);
        Assert.Equal(500f, config.Projectile.MuzzleOffset);
        Assert.Equal(1f, config.Projectile.AimAssistDotThreshold);
        Assert.True(warnings.Count >= 11, $"Expected a warning per clamped field, got {warnings.Count}.");
        Assert.All(warnings, warning => Assert.Contains("clamped", warning, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void CombatTuningServiceAliasLoadsFromAnExplicitDirectory()
    {
        using TempDirectory directory = new();
        File.WriteAllText(
            Path.Combine(directory.Path, DataLoader.CombatFileName),
            """{ "action": { "dodgeStaminaCost": 3 } }""");

        CombatTuningConfig config = CombatTuningService.Load(directory.Path);

        Assert.Equal(3f, config.Action.DodgeStaminaCost);
        Assert.Equal(ActionStateSystem.DodgeStaminaCost, CombatTuningConfig.Default.Action.DodgeStaminaCost);
    }

    private sealed class TempDirectory : IDisposable
    {
        public TempDirectory()
        {
            Path = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                "vaelmoor-combat-tuning-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            if (Directory.Exists(Path))
            {
                Directory.Delete(Path, recursive: true);
            }
        }
    }
}
