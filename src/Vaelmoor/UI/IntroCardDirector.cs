namespace Vaelmoor.UI;

/// <summary>Kind of intro card currently on screen (T26.7).</summary>
public enum IntroCardKind
{
    None,
    Zone,
    Boss,
}

/// <summary>
/// State machine for the localized zone entry card and boss intro card (T26.7). Trigger-once flags are
/// kept per run and cleared by <see cref="ResetRun"/>. The per-frame path (<see cref="Update"/>, property
/// reads) allocates nothing and never blocks or owns input: the HUD only passes the confirm press in.
/// </summary>
public sealed class IntroCardDirector
{
    /// <summary>Seconds a zone entry card stays on screen before fading out.</summary>
    public const float ZoneCardDuration = 4.2f;

    /// <summary>Seconds a boss intro card stays on screen before fading out.</summary>
    public const float BossCardDuration = 3.6f;

    /// <summary>Seconds of the fade-in at the start of a card.</summary>
    public const float FadeInDuration = 0.45f;

    /// <summary>Seconds of the fade-out at the end of a card.</summary>
    public const float FadeOutDuration = 0.7f;

    private readonly HashSet<string> _seenZones = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _seenBosses = new(StringComparer.OrdinalIgnoreCase);
    private float _elapsed;
    private float _duration;

    /// <summary>Kind of card currently active, or <see cref="IntroCardKind.None"/>.</summary>
    public IntroCardKind Kind { get; private set; } = IntroCardKind.None;

    /// <summary>Localized title of the active card, or empty when none is shown.</summary>
    public string Title { get; private set; } = string.Empty;

    /// <summary>Localized subtitle or epithet of the active card, or empty when none is shown.</summary>
    public string Subtitle { get; private set; } = string.Empty;

    /// <summary>Localization key of the active title, used to re-resolve on a language switch.</summary>
    public string TitleKey { get; private set; } = string.Empty;

    /// <summary>Localization key of the active subtitle, used to re-resolve on a language switch.</summary>
    public string SubtitleKey { get; private set; } = string.Empty;

    /// <summary>True while a card is fading in, holding or fading out.</summary>
    public bool IsVisible => Kind != IntroCardKind.None;

    /// <summary>True while the active card is a boss intro card.</summary>
    public bool IsBossCard => Kind == IntroCardKind.Boss;

    /// <summary>Seconds the active card has been visible.</summary>
    public float Elapsed => _elapsed;

    /// <summary>Total lifetime of the active card in seconds.</summary>
    public float Duration => _duration;

    /// <summary>Current opacity of the active card, 0 to 1.</summary>
    public float Alpha => Kind == IntroCardKind.None
        ? 0f
        : ComputeAlpha(_elapsed, _duration, FadeInDuration, FadeOutDuration);

    /// <summary>Localization key of a zone card title.</summary>
    public static string GetZoneTitleKey(string zoneId) => "zone." + zoneId;

    /// <summary>Localization key of a zone card subtitle.</summary>
    public static string GetZoneSubtitleKey(string zoneId) => "zone." + zoneId + ".subtitle";

    /// <summary>Localization key of a boss epithet derived from its name key.</summary>
    public static string GetBossEpithetKey(string bossNameKey)
    {
        if (string.IsNullOrEmpty(bossNameKey))
        {
            return string.Empty;
        }

        if (bossNameKey.EndsWith(".name", StringComparison.Ordinal))
        {
            return string.Concat(bossNameKey.AsSpan(0, bossNameKey.Length - ".name".Length), ".epithet");
        }

        return bossNameKey + ".epithet";
    }

    /// <summary>Fade-in and fade-out opacity for a card at <paramref name="elapsed"/> of its lifetime.</summary>
    public static float ComputeAlpha(float elapsed, float duration, float fadeIn, float fadeOut)
    {
        if (duration <= 0f || elapsed <= 0f || elapsed >= duration)
        {
            return 0f;
        }

        float fadeInAlpha = fadeIn > 0f ? elapsed / fadeIn : 1f;
        float fadeOutAlpha = fadeOut > 0f ? (duration - elapsed) / fadeOut : 1f;
        float alpha = MathF.Min(fadeInAlpha, fadeOutAlpha);
        return Math.Clamp(alpha, 0f, 1f);
    }

    /// <summary>Shows the zone card once per run. Returns false when the zone was already shown or the id is blank.</summary>
    public bool TryShowZone(string zoneId, string title, string subtitle)
    {
        if (string.IsNullOrWhiteSpace(zoneId) || !_seenZones.Add(zoneId))
        {
            return false;
        }

        Activate(
            IntroCardKind.Zone,
            GetZoneTitleKey(zoneId),
            GetZoneSubtitleKey(zoneId),
            title,
            subtitle,
            ZoneCardDuration);

        return true;
    }

    /// <summary>Shows the boss intro card once per run. Returns false when the boss was already shown or the id is blank.</summary>
    public bool TryShowBoss(string bossId, string title, string epithet)
    {
        if (string.IsNullOrWhiteSpace(bossId) || !_seenBosses.Add(bossId))
        {
            return false;
        }

        Activate(
            IntroCardKind.Boss,
            bossId,
            GetBossEpithetKey(bossId),
            title,
            epithet,
            BossCardDuration);

        return true;
    }

    /// <summary>Whether the zone card already fired this run.</summary>
    public bool HasSeenZone(string zoneId) => !string.IsNullOrEmpty(zoneId) && _seenZones.Contains(zoneId);

    /// <summary>Whether the boss card already fired this run.</summary>
    public bool HasSeenBoss(string bossId) => !string.IsNullOrEmpty(bossId) && _seenBosses.Contains(bossId);

    /// <summary>Advances the active card. A confirm press dismisses it at once without touching game input.</summary>
    public void Update(float dt, bool skipPressed)
    {
        if (Kind == IntroCardKind.None)
        {
            return;
        }

        if (skipPressed)
        {
            Dismiss();
            return;
        }

        _elapsed += MathF.Max(dt, 0f);

        if (_elapsed >= _duration)
        {
            Dismiss();
        }
    }

    /// <summary>Hides the active card immediately.</summary>
    public void Dismiss()
    {
        Kind = IntroCardKind.None;
        _elapsed = 0f;
        _duration = 0f;
        Title = string.Empty;
        Subtitle = string.Empty;
        TitleKey = string.Empty;
        SubtitleKey = string.Empty;
    }

    /// <summary>Replaces the active card text after a language switch without restarting its timer.</summary>
    public void RefreshText(string title, string subtitle)
    {
        if (Kind == IntroCardKind.None)
        {
            return;
        }

        Title = title ?? string.Empty;
        Subtitle = subtitle ?? string.Empty;
    }

    /// <summary>Clears the per-run seen flags and hides the active card for a new run or NG+ cycle.</summary>
    public void ResetRun()
    {
        _seenZones.Clear();
        _seenBosses.Clear();
        Dismiss();
    }

    private void Activate(
        IntroCardKind kind,
        string titleKey,
        string subtitleKey,
        string title,
        string subtitle,
        float duration)
    {
        Kind = kind;
        TitleKey = string.IsNullOrEmpty(titleKey) ? string.Empty : titleKey;
        SubtitleKey = string.IsNullOrEmpty(subtitleKey) ? string.Empty : subtitleKey;
        Title = string.IsNullOrEmpty(title) ? string.Empty : title;
        Subtitle = string.IsNullOrEmpty(subtitle) ? string.Empty : subtitle;
        _elapsed = 0f;
        _duration = MathF.Max(duration, 0.01f);
    }
}
