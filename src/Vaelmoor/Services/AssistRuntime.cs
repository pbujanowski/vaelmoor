using Vaelmoor.Models;

namespace Vaelmoor.Services;

/// <summary>
/// Live multipliers of the optional accessibility assist preset (T24.3). The preset is tracked by its own
/// <see cref="IsEnabled"/> flag and is never folded into <see cref="VowEffects"/> or the active Run Vows, so assist
/// state and Vow bonuses stay distinct. Reads are allocation-free and safe in per-frame paths.
/// </summary>
public sealed class AssistRuntime
{
    private readonly AssistTuning _tuning;

    public AssistRuntime(CombatTuningConfig? tuning = null)
    {
        _tuning = (tuning ?? CombatTuningConfig.Default).Assist ?? AssistTuning.Default;
        Apply(AssistPreset.Off);
    }

    /// <summary>Distinct assist flag; never derived from or written into Vow state.</summary>
    public bool IsEnabled { get; private set; }

    /// <summary>Active preset value.</summary>
    public AssistPreset Preset { get; private set; }

    /// <summary>Multiplier applied to damage dealt by enemies to the player.</summary>
    public float EnemyDamageMultiplier { get; private set; } = 1f;

    /// <summary>Multiplier applied to enemy attack wind-up windows.</summary>
    public float TelegraphWindowMultiplier { get; private set; } = 1f;

    /// <summary>Multiplier applied to Dread gained by the player.</summary>
    public float DreadGainMultiplier { get; private set; } = 1f;

    /// <summary>Applies a preset immediately; unknown values fall back to <see cref="AssistPreset.Off"/>.</summary>
    public void Apply(AssistPreset preset)
    {
        Preset = Enum.IsDefined(preset) ? preset : AssistPreset.Off;
        IsEnabled = Preset == AssistPreset.PilgrimsMercy;
        EnemyDamageMultiplier = IsEnabled ? SafeMultiplier(_tuning.EnemyDamageMultiplier) : 1f;
        TelegraphWindowMultiplier = IsEnabled ? SafeMultiplier(_tuning.TelegraphWindowMultiplier) : 1f;
        DreadGainMultiplier = IsEnabled ? SafeMultiplier(_tuning.DreadGainMultiplier) : 1f;
    }

    /// <summary>Scales an enemy damage amount by the active assist preset.</summary>
    public float ScaleEnemyDamage(float damage)
    {
        return IsEnabled ? damage * EnemyDamageMultiplier : damage;
    }

    /// <summary>Scales an enemy telegraph window by the active assist preset.</summary>
    public float ScaleTelegraphWindow(float duration)
    {
        return IsEnabled ? duration * TelegraphWindowMultiplier : duration;
    }

    /// <summary>Scales Dread gain by the active assist preset.</summary>
    public float ScaleDreadGain(float gain)
    {
        return IsEnabled ? gain * DreadGainMultiplier : gain;
    }

    private static float SafeMultiplier(float value)
    {
        return float.IsFinite(value) && value > 0f ? value : 1f;
    }
}
