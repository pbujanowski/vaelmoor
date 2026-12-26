using Vaelmoor.Services;

namespace Vaelmoor.UI;

/// <summary>Fixed order of the HUD control legend rows (T7.3); the legend never shows more than five.</summary>
public enum ControlLegendSlot
{
    Attack = 0,
    Guard = 1,
    Footwork = 2,
    Lantern = 3,
    Contextual = 4,
}

/// <summary>What the fifth, contextual legend row shows.</summary>
public enum ControlLegendContext
{
    /// <summary>Nothing to interact with: the contextual row is hidden.</summary>
    None = 0,

    /// <summary>An NPC, campfire or world drop is in reach: the row shows interact.</summary>
    Interact = 1,
}

/// <summary>
/// State and string cache of the input-aware HUD control legend (T7.3), decoupled from
/// <c>GraphicsDevice</c> and <c>SpriteBatch</c> so xUnit can test it without an OpenGL context.
/// <para>
/// <see cref="Refresh"/> resolves the localization string references once per real state change and stores them in
/// fixed-size arrays, so neither <see cref="Refresh"/> nor the renderer formats or concatenates a string per frame.
/// </para>
/// </summary>
public sealed class ControlLegendCache : IDisposable
{
    /// <summary>Number of legend rows: attack, guard, footwork, lantern and the contextual row.</summary>
    public const int SlotCount = 5;

    /// <summary>Alpha of the legend in a hostile zone; the camp keeps full opacity.</summary>
    public const float HostileAlpha = 0.45f;

    /// <summary>Alpha of the legend in a safe zone.</summary>
    public const float SafeZoneAlpha = 1f;

    /// <summary>Badge text per slot for the keyboard, without brackets (the font has no bracket glyphs).</summary>
    private static readonly string[] _keyboardBadges = { "J", "K", "SPACE", "F", "E" };

    /// <summary>Badge text per slot for the gamepad.</summary>
    private static readonly string[] _gamePadBadges = { "X", "LB", "A / B", "RB", "A" };

    private static readonly string[] _keyboardContextBadges = { "", "E" };
    private static readonly string[] _gamePadContextBadges = { "", "A" };

    private readonly LocalizationService _localization;
    private readonly string[] _badges = new string[SlotCount];
    private readonly string[] _labels = new string[SlotCount];

    public ControlLegendCache(LocalizationService localization)
    {
        ArgumentNullException.ThrowIfNull(localization);

        _localization = localization;
        IsLegendVisible = true;
        IsZoneSafe = true;
        Refresh();
        _localization.Changed += OnLocalizationChanged;
    }

    /// <summary>Re-resolves every label in the new language; called on a real language switch only.</summary>
    private void OnLocalizationChanged(LocalizationChangedEvent evt)
    {
        Refresh();
    }

    /// <summary>Stops listening to the localization service, so a disposed cache never refreshes again.</summary>
    public void Dispose()
    {
        _localization.Changed -= OnLocalizationChanged;
    }

    /// <summary>Device whose prompts are cached.</summary>
    public InputDeviceType Device { get; private set; } = InputDeviceType.Keyboard;

    /// <summary>Row content of the fifth slot.</summary>
    public ControlLegendContext Context { get; private set; } = ControlLegendContext.None;

    /// <summary>Number of rows currently drawn; the contextual row appears only when in range.</summary>
    public int VisibleSlotCount => Context == ControlLegendContext.Interact ? SlotCount : SlotCount - 1;

    /// <summary>True while the off-hand lantern is lit, so the fourth row asks to extinguish it.</summary>
    public bool IsLanternLit { get; private set; }

    /// <summary>True in a safe zone such as <c>VaelmoorCamp</c>.</summary>
    public bool IsZoneSafe { get; private set; }

    /// <summary>True while the player wants the legend on screen; H or DPad down toggles it (T7.3 spec name).</summary>
    public bool IsLegendVisible { get; private set; }

    /// <summary>Opacity of every legend color: full in a safe zone, dimmed in a hostile one.</summary>
    public float Alpha => IsZoneSafe ? SafeZoneAlpha : HostileAlpha;

    /// <summary>Cached badge text of every row, in <see cref="ControlLegendSlot"/> order.</summary>
    public ReadOnlySpan<string> Badges => _badges;

    /// <summary>Cached action label of every row, in <see cref="ControlLegendSlot"/> order.</summary>
    public ReadOnlySpan<string> Labels => _labels;

    /// <summary>Sets the device; returns true when the cached prompts must be refreshed.</summary>
    public bool SetDevice(InputDeviceType device)
    {
        if (device == Device)
        {
            return false;
        }

        Device = device;
        return true;
    }

    /// <summary>Sets the fifth row content; returns true when it changed.</summary>
    public bool SetContext(ControlLegendContext context)
    {
        if (context == Context)
        {
            return false;
        }

        Context = context;
        return true;
    }

    /// <summary>Shows Interact when an interactable is in reach and hides the contextual row otherwise.</summary>
    public bool SetInteractableInRange(bool inRange)
    {
        return SetContext(inRange ? ControlLegendContext.Interact : ControlLegendContext.None);
    }

    /// <summary>Sets the lantern state; returns true when the fourth row label must change.</summary>
    public bool SetLanternLit(bool isLit)
    {
        if (isLit == IsLanternLit)
        {
            return false;
        }

        IsLanternLit = isLit;
        return true;
    }

    /// <summary>Sets the zone safety; returns true when the dimming changed.</summary>
    public bool SetZoneSafe(bool isSafe)
    {
        if (isSafe == IsZoneSafe)
        {
            return false;
        }

        IsZoneSafe = isSafe;
        return true;
    }

    /// <summary>Shows or hides the legend.</summary>
    public void SetLegendVisible(bool isVisible)
    {
        IsLegendVisible = isVisible;
    }

    /// <summary>Shows the legend when hidden and hides it when shown.</summary>
    public void ToggleLegendVisible()
    {
        IsLegendVisible = !IsLegendVisible;
    }

    /// <summary>
    /// Resolves every badge and label into the fixed-size buffers. Call it from the constructor and on a real state
    /// change only: the method stores existing string references, so it never allocates.
    /// </summary>
    public void Refresh()
    {
        bool isGamePad = Device == InputDeviceType.GamePad;

        for (int i = 0; i < SlotCount - 1; i++)
        {
            _badges[i] = isGamePad ? _gamePadBadges[i] : _keyboardBadges[i];
        }

        _badges[(int)ControlLegendSlot.Contextual] = isGamePad
            ? _gamePadContextBadges[(int)Context]
            : _keyboardContextBadges[(int)Context];

        _labels[(int)ControlLegendSlot.Attack] = _localization.Get("hud.legend.attack");
        _labels[(int)ControlLegendSlot.Guard] = _localization.Get("hud.legend.guard");
        _labels[(int)ControlLegendSlot.Footwork] = _localization.Get("hud.legend.footwork");
        _labels[(int)ControlLegendSlot.Lantern] = _localization.Get(
            IsLanternLit ? "hud.legend.lantern.extinguish" : "hud.legend.lantern.light");
        _labels[(int)ControlLegendSlot.Contextual] = Context == ControlLegendContext.Interact
            ? _localization.Get("hud.legend.interact")
            : string.Empty;
    }
}
