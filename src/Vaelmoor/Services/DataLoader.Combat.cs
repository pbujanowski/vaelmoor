using System.Diagnostics;
using System.Text.Json;

namespace Vaelmoor.Services;

/// <summary>Cached allocation-free access point for the shipped combat tuning (T11.2).</summary>
public static class CombatTuningService
{
    /// <summary>Cached combat tuning loaded once from <c>Data/Combat/combat.json</c>.</summary>
    public static CombatTuningConfig Current => DataLoader.CombatDefaults;

    public static CombatTuningConfig Load(string combatDirectory, Action<string>? warningSink = null)
    {
        return DataLoader.LoadCombatConfig(combatDirectory, warningSink);
    }
}

public static partial class DataLoader
{
    public const string CombatFolderName = "Combat";

    public const string CombatFileName = "combat.json";

    private static CombatConfig? _combatDefaults;

    /// <summary>
    /// Shipped combat balance tuning, loaded once from <c>Data/Combat/combat.json</c>. A missing or malformed file
    /// falls back to the current baseline values (AGENTS.md fallback rule, T11.2).
    /// </summary>
    public static CombatConfig CombatDefaults => _combatDefaults ??= LoadCombatConfig();

    /// <summary>Alias of <see cref="CombatDefaults"/> for callers that name the type after <see cref="CombatTuningConfig"/>.</summary>
    public static CombatTuningConfig CombatTuningDefaults => CombatDefaults;

    /// <summary>Loads combat tuning from <c>{AppContext.BaseDirectory}/Data/Combat/combat.json</c>.</summary>
    public static CombatConfig LoadCombatConfig(Action<string>? warningSink = null)
    {
        return LoadCombatConfig(Path.Combine(AppContext.BaseDirectory, DataDirectoryName, CombatFolderName), warningSink);
    }

    /// <summary>Alias of <see cref="LoadCombatConfig(Action{string}?)"/>.</summary>
    public static CombatConfig LoadCombatTuningConfig(Action<string>? warningSink = null)
    {
        return LoadCombatConfig(warningSink);
    }

    /// <summary>
    /// Loads <c>combat.json</c> from <paramref name="combatDirectory"/>. Missing fields inherit the shipped defaults,
    /// out-of-range finite values are clamped into safe bounds with a warning, and a missing or invalid file returns
    /// the defaults without throwing.
    /// </summary>
    public static CombatConfig LoadCombatConfig(string combatDirectory, Action<string>? warningSink = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(combatDirectory);

        Action<string> warn = warningSink ?? CombatWarningSink;
        string path = Path.Combine(combatDirectory, CombatFileName);

        if (!File.Exists(path))
        {
            warn($"Combat data file not found: {path}; using defaults.");
            return new CombatConfig();
        }

        CombatFileDto? file;

        try
        {
            string json = File.ReadAllText(path);
            file = JsonSerializer.Deserialize<CombatFileDto>(json, _jsonOptions);
        }
        catch (JsonException exception)
        {
            warn($"Combat data file has invalid JSON ({path}): {exception.Message}; using defaults.");
            return new CombatConfig();
        }
        catch (IOException exception)
        {
            warn($"Combat data file could not be read ({path}): {exception.Message}; using defaults.");
            return new CombatConfig();
        }
        catch (UnauthorizedAccessException exception)
        {
            warn($"Combat data file could not be read ({path}): {exception.Message}; using defaults.");
            return new CombatConfig();
        }

        if (file is null)
        {
            warn($"Combat data file is empty or null: {path}; using defaults.");
            return new CombatConfig();
        }

        CombatTuningConfig defaults = CombatTuningConfig.Default;
        ActionTuning defaultAction = defaults.Action;
        MeleeTuning defaultMelee = defaults.Melee;
        DefenseTuning defaultDefense = defaults.Defense;
        ProjectileTuning defaultProjectile = defaults.Projectile;
        AssistTuning defaultAssist = defaults.Assist;
        ActionFileDto? action = file.Action;
        MeleeFileDto? melee = file.Melee;
        DefenseFileDto? defense = file.Defense;
        ProjectileFileDto? projectile = file.Projectile;
        AssistFileDto? assist = file.Assist;

        return new CombatConfig
        {
            Action = new ActionTuning
            {
                InputBufferWindow = Clamp(action?.InputBufferWindow, defaultAction.InputBufferWindow, 0f, 5f, "action.inputBufferWindow", path, warn),
                AttackStaminaCost = Clamp(action?.AttackStaminaCost, defaultAction.AttackStaminaCost, 0f, 1000f, "action.attackStaminaCost", path, warn),
                DodgeStaminaCost = Clamp(action?.DodgeStaminaCost, defaultAction.DodgeStaminaCost, 0f, 1000f, "action.dodgeStaminaCost", path, warn),
                AttackWindupDuration = Clamp(action?.AttackWindupDuration, defaultAction.AttackWindupDuration, 0f, 10f, "action.attackWindupDuration", path, warn),
                AttackActiveDuration = Clamp(action?.AttackActiveDuration, defaultAction.AttackActiveDuration, 0f, 10f, "action.attackActiveDuration", path, warn),
                AttackRecoveryDuration = Clamp(action?.AttackRecoveryDuration, defaultAction.AttackRecoveryDuration, 0f, 10f, "action.attackRecoveryDuration", path, warn),
                DodgeWindupDuration = Clamp(action?.DodgeWindupDuration, defaultAction.DodgeWindupDuration, 0f, 10f, "action.dodgeWindupDuration", path, warn),
                DodgeActiveDuration = Clamp(action?.DodgeActiveDuration, defaultAction.DodgeActiveDuration, 0f, 10f, "action.dodgeActiveDuration", path, warn),
                DodgeRecoveryDuration = Clamp(action?.DodgeRecoveryDuration, defaultAction.DodgeRecoveryDuration, 0f, 10f, "action.dodgeRecoveryDuration", path, warn),
                BackstepStaminaCost = Clamp(action?.BackstepStaminaCost, defaultAction.BackstepStaminaCost, 0f, 1000f, "action.backstepStaminaCost", path, warn),
                BackstepDistance = Clamp(action?.BackstepDistance, defaultAction.BackstepDistance, 0f, 1000f, "action.backstepDistance", path, warn),
                BackstepWindupDuration = Clamp(action?.BackstepWindupDuration, defaultAction.BackstepWindupDuration, 0f, 10f, "action.backstepWindupDuration", path, warn),
                BackstepActiveDuration = Clamp(action?.BackstepActiveDuration, defaultAction.BackstepActiveDuration, 0f, 10f, "action.backstepActiveDuration", path, warn),
                BackstepRecoveryDuration = Clamp(action?.BackstepRecoveryDuration, defaultAction.BackstepRecoveryDuration, 0f, 10f, "action.backstepRecoveryDuration", path, warn),
                MinimumAttackWindupDuration = Clamp(action?.MinimumAttackWindupDuration, defaultAction.MinimumAttackWindupDuration, 0f, 5f, "action.minimumAttackWindupDuration", path, warn),
            },
            Melee = new MeleeTuning
            {
                ConeDotThreshold = Clamp(melee?.ConeDotThreshold, defaultMelee.ConeDotThreshold, -1f, 1f, "melee.coneDotThreshold", path, warn),
                BackstabFacingDotThreshold = Clamp(melee?.BackstabFacingDotThreshold, defaultMelee.BackstabFacingDotThreshold, -1f, 1f, "melee.backstabFacingDotThreshold", path, warn),
                BackstabMultiplier = Clamp(melee?.BackstabMultiplier, defaultMelee.BackstabMultiplier, 0f, 100f, "melee.backstabMultiplier", path, warn),
                DefaultWeaponRange = Clamp(melee?.DefaultWeaponRange, defaultMelee.DefaultWeaponRange, 0f, 10000f, "melee.defaultWeaponRange", path, warn),
                DefaultKnockbackForce = Clamp(melee?.DefaultKnockbackForce, defaultMelee.DefaultKnockbackForce, 0f, 10000f, "melee.defaultKnockbackForce", path, warn),
                DefaultBaseDamage = Clamp(melee?.DefaultBaseDamage, defaultMelee.DefaultBaseDamage, 0f, 10000f, "melee.defaultBaseDamage", path, warn),
                DefaultStrengthDamageScale = Clamp(melee?.DefaultStrengthDamageScale, defaultMelee.DefaultStrengthDamageScale, 0f, 100f, "melee.defaultStrengthDamageScale", path, warn),
                DefaultDexterityDamageScale = Clamp(melee?.DefaultDexterityDamageScale, defaultMelee.DefaultDexterityDamageScale, 0f, 100f, "melee.defaultDexterityDamageScale", path, warn),
                MinimumLandedDamage = Clamp(melee?.MinimumLandedDamage, defaultMelee.MinimumLandedDamage, 0f, 10000f, "melee.minimumLandedDamage", path, warn),
                HitstopDuration = Clamp(melee?.HitstopDuration, defaultMelee.HitstopDuration, 0f, 1f, "melee.hitstopDuration", path, warn),
                CameraShakeIntensity = Clamp(melee?.CameraShakeIntensity, defaultMelee.CameraShakeIntensity, 0f, 100f, "melee.cameraShakeIntensity", path, warn),
                CameraShakeDuration = Clamp(melee?.CameraShakeDuration, defaultMelee.CameraShakeDuration, 0f, 5f, "melee.cameraShakeDuration", path, warn),
                GuardDamageMultiplier = Clamp(melee?.GuardDamageMultiplier, defaultMelee.GuardDamageMultiplier, 0f, 1f, "melee.guardDamageMultiplier", path, warn),
                GuardRecoilForce = Clamp(melee?.GuardRecoilForce, defaultMelee.GuardRecoilForce, 0f, 10000f, "melee.guardRecoilForce", path, warn),
                VenomEdgeDuration = Clamp(melee?.VenomEdgeDuration, defaultMelee.VenomEdgeDuration, 0f, 60f, "melee.venomEdgeDuration", path, warn),
                VenomEdgeDamageRank1 = Clamp(melee?.VenomEdgeDamageRank1, defaultMelee.VenomEdgeDamageRank1, 0f, 10000f, "melee.venomEdgeDamageRank1", path, warn),
                VenomEdgeDamageRank2 = Clamp(melee?.VenomEdgeDamageRank2, defaultMelee.VenomEdgeDamageRank2, 0f, 10000f, "melee.venomEdgeDamageRank2", path, warn),
            },
            Defense = new DefenseTuning
            {
                FrontalBlockDotThreshold = Clamp(defense?.FrontalBlockDotThreshold, defaultDefense.FrontalBlockDotThreshold, -1f, 1f, "defense.frontalBlockDotThreshold", path, warn),
                BlockedDamageMultiplier = Clamp(defense?.BlockedDamageMultiplier, defaultDefense.BlockedDamageMultiplier, 0f, 1f, "defense.blockedDamageMultiplier", path, warn),
                BlockStaminaCost = Clamp(defense?.BlockStaminaCost, defaultDefense.BlockStaminaCost, 0f, 1000f, "defense.blockStaminaCost", path, warn),
                ParryWindow = Clamp(defense?.ParryWindow, defaultDefense.ParryWindow, 0f, 5f, "defense.parryWindow", path, warn),
                ParryStaggerDuration = Clamp(defense?.ParryStaggerDuration, defaultDefense.ParryStaggerDuration, 0f, 10f, "defense.parryStaggerDuration", path, warn),
                StaminaBreakStaggerDuration = Clamp(defense?.StaminaBreakStaggerDuration, defaultDefense.StaminaBreakStaggerDuration, 0f, 10f, "defense.staminaBreakStaggerDuration", path, warn),
                ShadowstepDistance = Clamp(defense?.ShadowstepDistance, defaultDefense.ShadowstepDistance, 0f, 10000f, "defense.shadowstepDistance", path, warn),
                ShadowstepRange = Clamp(defense?.ShadowstepRange, defaultDefense.ShadowstepRange, 0f, 10000f, "defense.shadowstepRange", path, warn),
                ShadowstepStaminaCost = Clamp(defense?.ShadowstepStaminaCost, defaultDefense.ShadowstepStaminaCost, 0f, 1000f, "defense.shadowstepStaminaCost", path, warn),
                ShadowstepInvulnerability = Clamp(defense?.ShadowstepInvulnerability, defaultDefense.ShadowstepInvulnerability, 0f, 10f, "defense.shadowstepInvulnerability", path, warn),
                SnapShotInvulnerability = Clamp(defense?.SnapShotInvulnerability, defaultDefense.SnapShotInvulnerability, 0f, 10f, "defense.snapShotInvulnerability", path, warn),
                SnapShotRange = Clamp(defense?.SnapShotRange, defaultDefense.SnapShotRange, 0f, 100000f, "defense.snapShotRange", path, warn),
                SnapShotConeDotThreshold = Clamp(defense?.SnapShotConeDotThreshold, defaultDefense.SnapShotConeDotThreshold, -1f, 1f, "defense.snapShotConeDotThreshold", path, warn),
                SnapShotDamage = Clamp(defense?.SnapShotDamage, defaultDefense.SnapShotDamage, 0f, 10000f, "defense.snapShotDamage", path, warn),
                SnapShotSlowFactor = Clamp(defense?.SnapShotSlowFactor, defaultDefense.SnapShotSlowFactor, 0f, 1f, "defense.snapShotSlowFactor", path, warn),
                SnapShotSlowDuration = Clamp(defense?.SnapShotSlowDuration, defaultDefense.SnapShotSlowDuration, 0f, 60f, "defense.snapShotSlowDuration", path, warn),
                GuardBreakThreshold = Clamp(defense?.GuardBreakThreshold, defaultDefense.GuardBreakThreshold, 0f, 100000f, "defense.guardBreakThreshold", path, warn),
                GuardBreakGainPerHit = Clamp(defense?.GuardBreakGainPerHit, defaultDefense.GuardBreakGainPerHit, 0f, 100000f, "defense.guardBreakGainPerHit", path, warn),
                GuardBreakFlatGain = Clamp(defense?.GuardBreakFlatGain, defaultDefense.GuardBreakFlatGain, 0f, 100000f, "defense.guardBreakFlatGain", path, warn),
                GuardBreakDecayPerSecond = Clamp(defense?.GuardBreakDecayPerSecond, defaultDefense.GuardBreakDecayPerSecond, 0f, 100000f, "defense.guardBreakDecayPerSecond", path, warn),
                PostAttackGuardDrop = Clamp(defense?.PostAttackGuardDrop, defaultDefense.PostAttackGuardDrop, 0f, 10f, "defense.postAttackGuardDrop", path, warn),
                GuardBreakStaggerDuration = Clamp(defense?.GuardBreakStaggerDuration, defaultDefense.GuardBreakStaggerDuration, 0f, 10f, "defense.guardBreakStaggerDuration", path, warn),
                GuardArcDotThreshold = Clamp(defense?.GuardArcDotThreshold, defaultDefense.GuardArcDotThreshold, -1f, 1f, "defense.guardArcDotThreshold", path, warn),
                ShieldBashDamageRank1 = Clamp(defense?.ShieldBashDamageRank1, defaultDefense.ShieldBashDamageRank1, 0f, 10000f, "defense.shieldBashDamageRank1", path, warn),
                ShieldBashDamageRank2 = Clamp(defense?.ShieldBashDamageRank2, defaultDefense.ShieldBashDamageRank2, 0f, 10000f, "defense.shieldBashDamageRank2", path, warn),
                ShieldBashKnockbackForce = Clamp(defense?.ShieldBashKnockbackForce, defaultDefense.ShieldBashKnockbackForce, 0f, 10000f, "defense.shieldBashKnockbackForce", path, warn),
                LanternWardRadius = Clamp(defense?.LanternWardRadius, defaultDefense.LanternWardRadius, 0f, 10000f, "defense.lanternWardRadius", path, warn),
                LanternWardSlowMultiplier = Clamp(defense?.LanternWardSlowMultiplier, defaultDefense.LanternWardSlowMultiplier, 0f, 1f, "defense.lanternWardSlowMultiplier", path, warn),
                LanternWardSlowDuration = Clamp(defense?.LanternWardSlowDuration, defaultDefense.LanternWardSlowDuration, 0f, 60f, "defense.lanternWardSlowDuration", path, warn),
                IronResolveReductionRank1 = Clamp(defense?.IronResolveReductionRank1, defaultDefense.IronResolveReductionRank1, 0f, 1f, "defense.ironResolveReductionRank1", path, warn),
                IronResolveReductionRank2 = Clamp(defense?.IronResolveReductionRank2, defaultDefense.IronResolveReductionRank2, 0f, 1f, "defense.ironResolveReductionRank2", path, warn),
                ShadowVeilDurationRank1 = Clamp(defense?.ShadowVeilDurationRank1, defaultDefense.ShadowVeilDurationRank1, 0f, 60f, "defense.shadowVeilDurationRank1", path, warn),
                ShadowVeilDurationRank2 = Clamp(defense?.ShadowVeilDurationRank2, defaultDefense.ShadowVeilDurationRank2, 0f, 60f, "defense.shadowVeilDurationRank2", path, warn),
            },
            Projectile = new ProjectileTuning
            {
                AimAssistDotThreshold = Clamp(projectile?.AimAssistDotThreshold, defaultProjectile.AimAssistDotThreshold, -1f, 1f, "projectile.aimAssistDotThreshold", path, warn),
                MuzzleOffset = Clamp(projectile?.MuzzleOffset, defaultProjectile.MuzzleOffset, 0f, 500f, "projectile.muzzleOffset", path, warn),
                ProjectileColliderSize = ClampInt(projectile?.ProjectileColliderSize, defaultProjectile.ProjectileColliderSize, 1, 128, "projectile.projectileColliderSize", path, warn),
                DefaultBodyRadius = Clamp(projectile?.DefaultBodyRadius, defaultProjectile.DefaultBodyRadius, 1f, 500f, "projectile.defaultBodyRadius", path, warn),
                SnapShotRange = Clamp(projectile?.SnapShotRange, defaultProjectile.SnapShotRange, 0f, 100000f, "projectile.snapShotRange", path, warn),
                SilveredTipsIgnoreRank1 = Clamp(projectile?.SilveredTipsIgnoreRank1, defaultProjectile.SilveredTipsIgnoreRank1, 0f, 1f, "projectile.silveredTipsIgnoreRank1", path, warn),
                SilveredTipsIgnoreRank2 = Clamp(projectile?.SilveredTipsIgnoreRank2, defaultProjectile.SilveredTipsIgnoreRank2, 0f, 1f, "projectile.silveredTipsIgnoreRank2", path, warn),
                PinnedDownDurationRank1 = Clamp(projectile?.PinnedDownDurationRank1, defaultProjectile.PinnedDownDurationRank1, 0f, 60f, "projectile.pinnedDownDurationRank1", path, warn),
                PinnedDownDurationRank2 = Clamp(projectile?.PinnedDownDurationRank2, defaultProjectile.PinnedDownDurationRank2, 0f, 60f, "projectile.pinnedDownDurationRank2", path, warn),
                ProjectileKnockbackForce = Clamp(projectile?.ProjectileKnockbackForce, defaultProjectile.ProjectileKnockbackForce, 0f, 10000f, "projectile.projectileKnockbackForce", path, warn),
            },
            Assist = new AssistTuning
            {
                EnemyDamageMultiplier = Clamp(assist?.EnemyDamageMultiplier, defaultAssist.EnemyDamageMultiplier, 0.25f, 1f, "assist.enemyDamageMultiplier", path, warn),
                TelegraphWindowMultiplier = Clamp(assist?.TelegraphWindowMultiplier, defaultAssist.TelegraphWindowMultiplier, 1f, 2f, "assist.telegraphWindowMultiplier", path, warn),
                DreadGainMultiplier = Clamp(assist?.DreadGainMultiplier, defaultAssist.DreadGainMultiplier, 0.25f, 1f, "assist.dreadGainMultiplier", path, warn),
            },
        };
    }

    /// <summary>Alias of <see cref="LoadCombatConfig(string, Action{string}?)"/>.</summary>
    public static CombatConfig LoadCombatTuningConfig(string combatDirectory, Action<string>? warningSink = null)
    {
        return LoadCombatConfig(combatDirectory, warningSink);
    }

    private static float Clamp(float? value, float fallback, float min, float max, string name, string path, Action<string> warn)
    {
        if (!value.HasValue)
        {
            return fallback;
        }

        float raw = value.Value;

        if (!float.IsFinite(raw))
        {
            warn($"Combat tuning '{name}' in {path} is not finite; using default {fallback}.");
            return fallback;
        }

        if (raw < min || raw > max)
        {
            float clamped = Math.Clamp(raw, min, max);
            warn($"Combat tuning '{name}' in {path} ({raw}) is outside [{min}, {max}]; clamped to {clamped}.");
            return clamped;
        }

        return raw;
    }

    private static int ClampInt(int? value, int fallback, int min, int max, string name, string path, Action<string> warn)
    {
        if (!value.HasValue)
        {
            return fallback;
        }

        int raw = value.Value;

        if (raw < min || raw > max)
        {
            int clamped = Math.Clamp(raw, min, max);
            warn($"Combat tuning '{name}' in {path} ({raw}) is outside [{min}, {max}]; clamped to {clamped}.");
            return clamped;
        }

        return raw;
    }

    private static void CombatWarningSink(string message)
    {
        Debug.WriteLine("[CombatTuning] " + message);
    }

    private sealed class CombatFileDto
    {
        public ActionFileDto? Action { get; set; }

        public MeleeFileDto? Melee { get; set; }

        public DefenseFileDto? Defense { get; set; }

        public ProjectileFileDto? Projectile { get; set; }

        public AssistFileDto? Assist { get; set; }
    }

    private sealed class AssistFileDto
    {
        public float? EnemyDamageMultiplier { get; set; }

        public float? TelegraphWindowMultiplier { get; set; }

        public float? DreadGainMultiplier { get; set; }
    }

    private sealed class ActionFileDto
    {
        public float? InputBufferWindow { get; set; }

        public float? AttackStaminaCost { get; set; }

        public float? DodgeStaminaCost { get; set; }

        public float? AttackWindupDuration { get; set; }

        public float? AttackActiveDuration { get; set; }

        public float? AttackRecoveryDuration { get; set; }

        public float? DodgeWindupDuration { get; set; }

        public float? DodgeActiveDuration { get; set; }

        public float? DodgeRecoveryDuration { get; set; }

        public float? BackstepStaminaCost { get; set; }

        public float? BackstepDistance { get; set; }

        public float? BackstepWindupDuration { get; set; }

        public float? BackstepActiveDuration { get; set; }

        public float? BackstepRecoveryDuration { get; set; }

        public float? MinimumAttackWindupDuration { get; set; }
    }

    private sealed class MeleeFileDto
    {
        public float? ConeDotThreshold { get; set; }

        public float? BackstabFacingDotThreshold { get; set; }

        public float? BackstabMultiplier { get; set; }

        public float? DefaultWeaponRange { get; set; }

        public float? DefaultKnockbackForce { get; set; }

        public float? DefaultBaseDamage { get; set; }

        public float? DefaultStrengthDamageScale { get; set; }

        public float? DefaultDexterityDamageScale { get; set; }

        public float? MinimumLandedDamage { get; set; }

        public float? HitstopDuration { get; set; }

        public float? CameraShakeIntensity { get; set; }

        public float? CameraShakeDuration { get; set; }

        public float? GuardDamageMultiplier { get; set; }

        public float? GuardRecoilForce { get; set; }

        public float? VenomEdgeDuration { get; set; }

        public float? VenomEdgeDamageRank1 { get; set; }

        public float? VenomEdgeDamageRank2 { get; set; }
    }

    private sealed class DefenseFileDto
    {
        public float? FrontalBlockDotThreshold { get; set; }

        public float? BlockedDamageMultiplier { get; set; }

        public float? BlockStaminaCost { get; set; }

        public float? ParryWindow { get; set; }

        public float? ParryStaggerDuration { get; set; }

        public float? StaminaBreakStaggerDuration { get; set; }

        public float? ShadowstepDistance { get; set; }

        public float? ShadowstepRange { get; set; }

        public float? ShadowstepStaminaCost { get; set; }

        public float? ShadowstepInvulnerability { get; set; }

        public float? SnapShotInvulnerability { get; set; }

        public float? SnapShotRange { get; set; }

        public float? SnapShotConeDotThreshold { get; set; }

        public float? SnapShotDamage { get; set; }

        public float? SnapShotSlowFactor { get; set; }

        public float? SnapShotSlowDuration { get; set; }

        public float? GuardBreakThreshold { get; set; }

        public float? GuardBreakGainPerHit { get; set; }

        public float? GuardBreakFlatGain { get; set; }

        public float? GuardBreakDecayPerSecond { get; set; }

        public float? PostAttackGuardDrop { get; set; }

        public float? GuardBreakStaggerDuration { get; set; }

        public float? GuardArcDotThreshold { get; set; }

        public float? ShieldBashDamageRank1 { get; set; }

        public float? ShieldBashDamageRank2 { get; set; }

        public float? ShieldBashKnockbackForce { get; set; }

        public float? LanternWardRadius { get; set; }

        public float? LanternWardSlowMultiplier { get; set; }

        public float? LanternWardSlowDuration { get; set; }

        public float? IronResolveReductionRank1 { get; set; }

        public float? IronResolveReductionRank2 { get; set; }

        public float? ShadowVeilDurationRank1 { get; set; }

        public float? ShadowVeilDurationRank2 { get; set; }
    }

    private sealed class ProjectileFileDto
    {
        public float? AimAssistDotThreshold { get; set; }

        public float? MuzzleOffset { get; set; }

        public int? ProjectileColliderSize { get; set; }

        public float? DefaultBodyRadius { get; set; }

        public float? SnapShotRange { get; set; }

        public float? SilveredTipsIgnoreRank1 { get; set; }

        public float? SilveredTipsIgnoreRank2 { get; set; }

        public float? PinnedDownDurationRank1 { get; set; }

        public float? PinnedDownDurationRank2 { get; set; }

        public float? ProjectileKnockbackForce { get; set; }
    }
}
