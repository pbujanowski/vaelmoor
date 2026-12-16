using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

using Vaelmoor.Components;
using Vaelmoor.Services;
using Vaelmoor.Systems;

namespace Vaelmoor.UI;

/// <summary>Kind of combat popup that rises from a world position.</summary>
public enum FloatingTextKind
{
    /// <summary>The damage that a target received, for example <c>-24</c>.</summary>
    Damage,

    /// <summary>Critical hit tag.</summary>
    Crit,

    /// <summary>Backstab tag, published by the melee system when a hit lands from behind.</summary>
    Backstab,

    /// <summary>Vanguard parry tag, published when a frontal hit was parried.</summary>
    Parry,

    /// <summary>Dodge or shadowstep tag, published when a hit was evaded.</summary>
    Dodge,

    /// <summary>Dread meter full tag, published by <see cref="StealthSystem"/>.</summary>
    DreadMax,

    /// <summary>Rattled warning tag, published when Dread crosses 50 (T6.4).</summary>
    DreadRattled,

    /// <summary>Terrified warning tag, published when Dread crosses 80 (T6.4).</summary>
    DreadTerrified,

    /// <summary>Lantern key pressed while no lantern sits in the off-hand slot.</summary>
    LanternNotEquipped,

    /// <summary>Lantern key pressed or lit lantern burned out with an empty oil flask.</summary>
    LanternNoOil,

    /// <summary>One-way gate refused to open from its blocked side (T8.1).</summary>
    GateLocked,

    /// <summary>One-way gate unlocked permanently from its reverse side (T8.1).</summary>
    GateUnlocked,

    /// <summary>Bestiary lore discovered from a corpse clue or lore altar (T8.4).</summary>
    LoreDiscovered,
}

/// <summary>One pooled popup of the floating combat text (T5.4). Pure data; the system owns the timers.</summary>
public struct FloatingText
{
    /// <summary>True while the popup is alive and drawn.</summary>
    public bool Active;

    public FloatingTextKind Kind;

    /// <summary>Damage of a <see cref="FloatingTextKind.Damage"/> popup; zero for the tag popups.</summary>
    public int Amount;

    /// <summary>World position of the popup center.</summary>
    public Vector2 Position;

    /// <summary>World units per second; popups rise and slow down.</summary>
    public Vector2 Velocity;

    /// <summary>Seconds left before the popup disappears.</summary>
    public float Remaining;

    /// <summary>Full lifetime of the popup in seconds, used for the fade.</summary>
    public float Lifetime;
}

/// <summary>
/// Combat juiciness layer (T5.4): subscribes to <see cref="DamageDealtEvent"/>, <see cref="BackstabEvent"/>,
/// <see cref="HitDefendedEvent"/> and <see cref="DreadMaxReachedEvent"/> and spawns pooled, rising text popups
/// (<c>-24</c>, <c>CRIT!</c>, <c>BACKSTAB!</c>, <c>PARRY!</c>, <c>DREAD MAX</c>) in world space.
/// <para>
/// The pool is a fixed array, filled round-robin and never grown, so publishing events and <see cref="Update"/>
/// allocate nothing. The popups are drawn with a tiny built-in 3x5 font through one 1x1 pixel texture, so no font
/// asset is needed and a missing sprite never crashes the overlay (AGENTS.md fallback rule).
/// </para>
/// <para>
/// Without a graphics device the system is headless: events still fill the pool and the timers still run, so the
/// logic is unit-testable without a window.
/// </para>
/// </summary>
public sealed class FloatingTextSystem : ISystem, IDisposable
{
    /// <summary>Number of popups the pool can hold at once.</summary>
    public const int MaxPopups = 48;

    /// <summary>Seconds a popup stays visible.</summary>
    public const float PopupLifetime = 0.9f;

    /// <summary>Rise speed of a fresh popup in world pixels per second.</summary>
    public const float RiseSpeed = 46f;

    /// <summary>Distance above the target center where a popup starts.</summary>
    public const float SpawnHeightOffset = 28f;

    /// <summary>Horizontal spread between two popups of the same hit, in world pixels.</summary>
    public const float HorizontalJitter = 12f;

    /// <summary>Pixel scale of the built-in font.</summary>
    public const int TextScale = 3;

    /// <summary>Width of one glyph cell in font pixels.</summary>
    public const int GlyphWidth = 3;

    /// <summary>Height of one glyph cell in font pixels.</summary>
    public const int GlyphHeight = 5;

    /// <summary>Horizontal gap between two glyph cells in font pixels.</summary>
    public const int GlyphSpacing = 1;

    /// <summary>Localization key of the critical hit tag.</summary>
    public const string CritLocalizationKey = "combat.text.crit";

    /// <summary>Localization key of the backstab tag.</summary>
    public const string BackstabLocalizationKey = "combat.text.backstab";

    /// <summary>Localization key of the parry tag.</summary>
    public const string ParryLocalizationKey = "combat.text.parry";

    /// <summary>Localization key of the dodge tag.</summary>
    public const string DodgeLocalizationKey = "combat.text.dodge";

    /// <summary>Localization key of the dread meter full tag.</summary>
    public const string DreadMaxLocalizationKey = "combat.text.dreadMax";

    /// <summary>Localization key of the Rattled warning tag (T6.4).</summary>
    public const string DreadRattledLocalizationKey = "combat.text.dreadRattled";

    /// <summary>Localization key of the Terrified warning tag (T6.4).</summary>
    public const string DreadTerrifiedLocalizationKey = "combat.text.dreadTerrified";

    /// <summary>Localization key of the missing-lantern warning.</summary>
    public const string LanternNotEquippedLocalizationKey = "combat.text.lanternNotEquipped";

    /// <summary>Localization key of the empty-oil warning.</summary>
    public const string LanternNoOilLocalizationKey = "combat.text.lanternNoOil";

    /// <summary>Localization key of the locked one-way gate message (T8.1).</summary>
    public const string GateLockedLocalizationKey = "world.prop.gateLocked";

    /// <summary>Localization key of the unlocked shortcut message (T8.1).</summary>
    public const string GateUnlockedLocalizationKey = "world.prop.gateUnlocked";

    /// <summary>Localization key of the lore discovery banner (T8.4).</summary>
    public const string LoreDiscoveredLocalizationKey = "world.prop.loreDiscovered";

    // Fallback labels for a headless system without a localization service. Player-facing text comes from JSON.
    private static readonly string _critLabel = "CRIT!";
    private static readonly string _backstabLabel = "BACKSTAB!";
    private static readonly string _parryLabel = "PARRY!";
    private static readonly string _dodgeLabel = "DODGE!";
    private static readonly string _dreadMaxLabel = "DREAD MAX";
    private static readonly string _dreadRattledLabel = "RATTLED";
    private static readonly string _dreadTerrifiedLabel = "TERRIFIED";
    private static readonly string _lanternNotEquippedLabel = "NO LANTERN";
    private static readonly string _lanternNoOilLabel = "NO OIL";
    private static readonly string _gateLockedLabel = "LOCKED FROM THE OTHER SIDE";
    private static readonly string _gateUnlockedLabel = "SHORTCUT UNLOCKED";
    private static readonly string _loreDiscoveredLabel = "LORE DISCOVERED";

    private static readonly Color _damageColor = new(255, 236, 228);
    private static readonly Color _critColor = new(255, 220, 96);
    private static readonly Color _backstabColor = new(255, 168, 72);
    private static readonly Color _parryColor = new(140, 226, 255);
    private static readonly Color _dodgeColor = new(150, 255, 206);
    private static readonly Color _dreadMaxColor = new(190, 122, 255);
    private static readonly Color _dreadRattledColor = new(216, 116, 96);
    private static readonly Color _dreadTerrifiedColor = new(238, 70, 66);
    private static readonly Color _lanternNotEquippedColor = new(226, 170, 92);
    private static readonly Color _lanternNoOilColor = new(240, 150, 64);
    private static readonly Color _gateLockedColor = new(226, 170, 92);
    private static readonly Color _gateUnlockedColor = new(150, 230, 170);
    private static readonly Color _loreDiscoveredColor = new(210, 180, 255);

    private static readonly Dictionary<char, string[]> _glyphs = CreateGlyphs();

    private readonly ComponentPool<TransformComponent> _transforms;
    private readonly EventBus _events;
    private readonly Camera2D? _camera;
    private readonly SpriteBatch? _spriteBatch;
    private readonly Texture2D? _pixel;
    private readonly FloatingText[] _popups = new FloatingText[MaxPopups];
    private readonly string[] _labels = new string[Enum.GetValues<FloatingTextKind>().Length];
    private readonly LocalizationService? _localization;

    private readonly Action<DamageDealtEvent> _damageHandler;
    private readonly Action<BackstabEvent> _backstabHandler;
    private readonly Action<HitDefendedEvent> _defendedHandler;
    private readonly Action<DreadMaxReachedEvent> _dreadMaxHandler;
    private readonly Action<DreadThresholdChangedEvent> _dreadThresholdHandler;
    private readonly Action<LanternUnavailableEvent> _lanternUnavailableHandler;
    private readonly Action<WorldPropMessageEvent> _worldPropMessageHandler;

    private int _nextSlot;
    private int _spawnCount;

    /// <summary>
    /// Creates the system and subscribes it to the combat events. Pass the camera and the graphics device to draw the
    /// popups; pass neither to run headless (tests).
    /// </summary>
    public FloatingTextSystem(
        EntityManager entities,
        EventBus events,
        Camera2D? camera = null,
        GraphicsDevice? graphicsDevice = null,
        LocalizationService? localization = null)
    {
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(events);

        if (graphicsDevice is not null && camera is null)
        {
            throw new ArgumentNullException(nameof(camera), "A camera is required to draw the floating text.");
        }

        _transforms = entities.GetPool<TransformComponent>();
        _events = events;
        _camera = camera;
        _localization = localization;

        // Resolve the tag text once, so drawing stays a plain array lookup (AGENTS.md localization rule).
        RefreshLabels();

        if (graphicsDevice is not null)
        {
            _spriteBatch = new SpriteBatch(graphicsDevice);
            _pixel = new Texture2D(graphicsDevice, 1, 1);
            _pixel.SetData(new[] { Color.White });
        }

        _damageHandler = OnDamageDealt;
        _backstabHandler = OnBackstab;
        _defendedHandler = OnHitDefended;
        _dreadMaxHandler = OnDreadMaxReached;
        _dreadThresholdHandler = OnDreadThresholdChanged;
        _lanternUnavailableHandler = OnLanternUnavailable;
        _worldPropMessageHandler = OnWorldPropMessage;

        _events.Subscribe(_damageHandler);
        _events.Subscribe(_backstabHandler);
        _events.Subscribe(_defendedHandler);
        _events.Subscribe(_dreadMaxHandler);
        _events.Subscribe(_dreadThresholdHandler);
        _events.Subscribe(_lanternUnavailableHandler);
        _events.Subscribe(_worldPropMessageHandler);

        if (_localization is not null)
        {
            _localization.Changed += OnLocalizationChanged;
        }
    }

    /// <summary>Re-resolves every cached tag label after a language switch (T7.3).</summary>
    private void OnLocalizationChanged(LocalizationChangedEvent evt)
    {
        RefreshLabels();
    }

    private void RefreshLabels()
    {
        for (int kind = 0; kind < _labels.Length; kind++)
        {
            _labels[kind] = ResolveLabel((FloatingTextKind)kind, _localization);
        }
    }

    /// <summary>True when the system has no graphics device and therefore never draws.</summary>
    public bool IsHeadless => _spriteBatch is null;

    /// <summary>Number of popups that are alive right now.</summary>
    public int ActiveCount
    {
        get
        {
            int count = 0;

            for (int i = 0; i < _popups.Length; i++)
            {
                if (_popups[i].Active)
                {
                    count++;
                }
            }

            return count;
        }
    }

    /// <summary>The whole pool, including inactive slots. Tests use it to inspect the spawned popups.</summary>
    public ReadOnlySpan<FloatingText> Popups => _popups;

    /// <summary>Text a popup of this kind shows: the localized tag, or the built-in fallback without a localization service.</summary>
    public string GetLabel(FloatingTextKind kind)
    {
        int index = (int)kind;
        return (uint)index < (uint)_labels.Length ? _labels[index] : string.Empty;
    }

    /// <summary>Fixed tag of a popup kind; the damage popup has no tag and returns an empty string.</summary>
    public static string GetTagLabel(FloatingTextKind kind)
    {
        return kind switch
        {
            FloatingTextKind.Crit => _critLabel,
            FloatingTextKind.Backstab => _backstabLabel,
            FloatingTextKind.Parry => _parryLabel,
            FloatingTextKind.Dodge => _dodgeLabel,
            FloatingTextKind.DreadMax => _dreadMaxLabel,
            FloatingTextKind.DreadRattled => _dreadRattledLabel,
            FloatingTextKind.DreadTerrified => _dreadTerrifiedLabel,
            FloatingTextKind.LanternNotEquipped => _lanternNotEquippedLabel,
            FloatingTextKind.LanternNoOil => _lanternNoOilLabel,
            FloatingTextKind.GateLocked => _gateLockedLabel,
            FloatingTextKind.GateUnlocked => _gateUnlockedLabel,
            FloatingTextKind.LoreDiscovered => _loreDiscoveredLabel,
            _ => string.Empty,
        };
    }

    /// <summary>Localization key of a tag popup; the damage popup has no tag and returns an empty key.</summary>
    public static string GetLocalizationKey(FloatingTextKind kind)
    {
        return kind switch
        {
            FloatingTextKind.Crit => CritLocalizationKey,
            FloatingTextKind.Backstab => BackstabLocalizationKey,
            FloatingTextKind.Parry => ParryLocalizationKey,
            FloatingTextKind.Dodge => DodgeLocalizationKey,
            FloatingTextKind.DreadMax => DreadMaxLocalizationKey,
            FloatingTextKind.DreadRattled => DreadRattledLocalizationKey,
            FloatingTextKind.DreadTerrified => DreadTerrifiedLocalizationKey,
            FloatingTextKind.LanternNotEquipped => LanternNotEquippedLocalizationKey,
            FloatingTextKind.LanternNoOil => LanternNoOilLocalizationKey,
            FloatingTextKind.GateLocked => GateLockedLocalizationKey,
            FloatingTextKind.GateUnlocked => GateUnlockedLocalizationKey,
            FloatingTextKind.LoreDiscovered => LoreDiscoveredLocalizationKey,
            _ => string.Empty,
        };
    }

    /// <summary>
    /// Damage shown by a popup: rounded to the nearest whole number and never below one, so a landed scratch still
    /// reads <c>-1</c> instead of <c>-0</c>.
    /// </summary>
    public static int GetDisplayDamage(float amount)
    {
        if (!float.IsFinite(amount))
        {
            return 1;
        }

        return Math.Max((int)MathF.Round(amount, MidpointRounding.AwayFromZero), 1);
    }

    /// <summary>
    /// True when the built-in font can draw <paramref name="glyph"/>. Unknown glyphs are skipped while drawing, so a
    /// localization test uses this to prove that every shipped tag renders.
    /// </summary>
    public static bool CanRender(char glyph)
    {
        return _glyphs.ContainsKey(char.ToUpperInvariant(glyph));
    }

    /// <summary>Base color of a popup kind.</summary>
    public static Color GetColor(FloatingTextKind kind)
    {
        return kind switch
        {
            FloatingTextKind.Crit => _critColor,
            FloatingTextKind.Backstab => _backstabColor,
            FloatingTextKind.Parry => _parryColor,
            FloatingTextKind.Dodge => _dodgeColor,
            FloatingTextKind.DreadMax => _dreadMaxColor,
            FloatingTextKind.DreadRattled => _dreadRattledColor,
            FloatingTextKind.DreadTerrified => _dreadTerrifiedColor,
            FloatingTextKind.LanternNotEquipped => _lanternNotEquippedColor,
            FloatingTextKind.LanternNoOil => _lanternNoOilColor,
            FloatingTextKind.GateLocked => _gateLockedColor,
            FloatingTextKind.GateUnlocked => _gateUnlockedColor,
            FloatingTextKind.LoreDiscovered => _loreDiscoveredColor,
            _ => _damageColor,
        };
    }

    /// <summary>Fade factor of a popup: fully opaque on spawn, transparent at the end of its lifetime.</summary>
    public static float GetOpacity(FloatingText text)
    {
        if (!text.Active || text.Lifetime <= 0f)
        {
            return 0f;
        }

        return Math.Clamp(text.Remaining / text.Lifetime, 0f, 1f);
    }

    /// <summary>World position of a popup for the given entity, or <see langword="false"/> when it has no transform.</summary>
    public bool TryGetPopupOrigin(int entityId, out Vector2 position)
    {
        if (_transforms.TryGet(entityId, out TransformComponent transform))
        {
            position = transform.Position;
            return true;
        }

        position = Vector2.Zero;
        return false;
    }

    /// <summary>Advances the popup timers and their rise. Allocates nothing.</summary>
    public void Update(float dt)
    {
        float step = MathF.Max(dt, 0f);

        for (int i = 0; i < _popups.Length; i++)
        {
            ref FloatingText text = ref _popups[i];

            if (!text.Active)
            {
                continue;
            }

            text.Remaining -= step;

            if (text.Remaining <= 0f)
            {
                text.Active = false;
                continue;
            }

            text.Position += text.Velocity * step;
        }
    }

    /// <summary>Draws every live popup in world space on top of the sprites.</summary>
    public void Draw()
    {
        if (_spriteBatch is null || _pixel is null || _camera is null)
        {
            return;
        }

        _spriteBatch.Begin(samplerState: SamplerState.PointClamp, transformMatrix: _camera.GetViewMatrix());

        for (int i = 0; i < _popups.Length; i++)
        {
            FloatingText text = _popups[i];

            if (!text.Active)
            {
                continue;
            }

            Color color = GetColor(text.Kind) * GetOpacity(text);

            if (text.Kind == FloatingTextKind.Damage)
            {
                DrawDamageNumber(text.Amount, text.Position, color);
            }
            else
            {
                DrawWord(GetLabel(text.Kind), text.Position, color);
            }
        }

        _spriteBatch.End();
    }

    public void Dispose()
    {
        _events.Unsubscribe(_damageHandler);
        _events.Unsubscribe(_backstabHandler);
        _events.Unsubscribe(_defendedHandler);
        _events.Unsubscribe(_dreadMaxHandler);
        _events.Unsubscribe(_dreadThresholdHandler);
        _events.Unsubscribe(_lanternUnavailableHandler);
        _events.Unsubscribe(_worldPropMessageHandler);

        if (_localization is not null)
        {
            _localization.Changed -= OnLocalizationChanged;
        }

        _spriteBatch?.Dispose();
        _pixel?.Dispose();
    }

    private void OnDamageDealt(DamageDealtEvent evt)
    {
        if (!TryGetPopupOrigin(evt.TargetId, out Vector2 position))
        {
            return;
        }

        Spawn(position, FloatingTextKind.Damage, GetDisplayDamage(evt.Amount));

        if (evt.IsCrit)
        {
            Spawn(position, FloatingTextKind.Crit, 0);
        }
    }

    private void OnBackstab(BackstabEvent evt)
    {
        if (TryGetPopupOrigin(evt.TargetId, out Vector2 position))
        {
            Spawn(position, FloatingTextKind.Backstab, 0);
        }
    }

    private void OnHitDefended(HitDefendedEvent evt)
    {
        FloatingTextKind kind = evt.Outcome switch
        {
            DefenseOutcome.Parried => FloatingTextKind.Parry,
            DefenseOutcome.Evaded => FloatingTextKind.Dodge,
            _ => FloatingTextKind.Damage,
        };

        // A blocked hit still takes reduced damage, so the damage number alone tells the story.
        if (kind == FloatingTextKind.Damage)
        {
            return;
        }

        if (TryGetPopupOrigin(evt.DefenderId, out Vector2 position))
        {
            Spawn(position, kind, 0);
        }
    }

    private void OnDreadMaxReached(DreadMaxReachedEvent evt)
    {
        Spawn(evt.Position, FloatingTextKind.DreadMax, 0);
    }

    /// <summary>
    /// Warns when Dread enters a worse band (T6.4). Recovering into a calmer band stays quiet, so the popup only
    /// marks the moment the penalties start.
    /// </summary>
    private void OnDreadThresholdChanged(DreadThresholdChangedEvent evt)
    {
        if (evt.Current <= evt.Previous)
        {
            return;
        }

        FloatingTextKind kind = evt.Current == DreadThreshold.Terrified
            ? FloatingTextKind.DreadTerrified
            : FloatingTextKind.DreadRattled;

        Spawn(evt.Position, kind, 0);
    }

    /// <summary>Warns above the player when the lantern is missing from the off-hand or has no oil left.</summary>
    private void OnLanternUnavailable(LanternUnavailableEvent evt)
    {
        FloatingTextKind kind = evt.Reason == LanternUnavailableReason.NoOil
            ? FloatingTextKind.LanternNoOil
            : FloatingTextKind.LanternNotEquipped;

        Spawn(evt.Position, kind, 0);
    }

    /// <summary>Shows the localized one-way gate feedback published by the world prop system (T8.1).</summary>
    private void OnWorldPropMessage(WorldPropMessageEvent evt)
    {
        FloatingTextKind kind = evt.Kind switch
        {
            WorldPropMessageKind.GateUnlocked => FloatingTextKind.GateUnlocked,
            WorldPropMessageKind.LoreDiscovered => FloatingTextKind.LoreDiscovered,
            _ => FloatingTextKind.GateLocked,
        };

        Spawn(evt.Position, kind, 0);
    }

    /// <summary>Writes one popup into the next free pool slot, or replaces the oldest when the pool is full.</summary>
    private void Spawn(Vector2 origin, FloatingTextKind kind, int amount)
    {
        int slot = FindFreeSlot();
        float jitter = ((_spawnCount % 3) - 1) * HorizontalJitter;
        _spawnCount++;

        _popups[slot] = new FloatingText
        {
            Active = true,
            Kind = kind,
            Amount = amount,
            Position = origin + new Vector2(jitter, -SpawnHeightOffset),
            Velocity = new Vector2(0f, -RiseSpeed),
            Remaining = PopupLifetime,
            Lifetime = PopupLifetime,
        };
    }

    /// <summary>Localized tag text, or the built-in label when no service (or no key) is available.</summary>
    private static string ResolveLabel(FloatingTextKind kind, LocalizationService? localization)
    {
        string fallback = GetTagLabel(kind);
        string key = GetLocalizationKey(kind);

        if (localization is null || key.Length == 0)
        {
            return fallback;
        }

        return localization.Get(key);
    }

    private int FindFreeSlot()
    {
        for (int offset = 0; offset < _popups.Length; offset++)
        {
            int index = (_nextSlot + offset) % _popups.Length;

            if (!_popups[index].Active)
            {
                _nextSlot = (index + 1) % _popups.Length;
                return index;
            }
        }

        // The pool is full: recycle the oldest slot and keep the newest feedback visible.
        int oldest = _nextSlot;
        _nextSlot = (_nextSlot + 1) % _popups.Length;
        return oldest;
    }

    private void DrawDamageNumber(int amount, Vector2 center, Color color)
    {
        Span<char> digits = stackalloc char[8];

        if (!amount.TryFormat(digits, out int written, default, System.Globalization.CultureInfo.InvariantCulture))
        {
            return;
        }

        int length = written + 1;
        float width = (length * GlyphAdvance) - (GlyphSpacing * TextScale);
        float x = center.X - (width * 0.5f);
        float y = center.Y - ((GlyphHeight * TextScale) * 0.5f);

        DrawGlyph('-', x, y, color);
        x += GlyphAdvance;

        for (int i = 0; i < written; i++)
        {
            DrawGlyph(digits[i], x, y, color);
            x += GlyphAdvance;
        }
    }

    private void DrawWord(string text, Vector2 center, Color color)
    {
        if (text.Length == 0)
        {
            return;
        }

        float width = (text.Length * GlyphAdvance) - (GlyphSpacing * TextScale);
        float x = center.X - (width * 0.5f);
        float y = center.Y - ((GlyphHeight * TextScale) * 0.5f);

        for (int i = 0; i < text.Length; i++)
        {
            DrawGlyph(text[i], x, y, color);
            x += GlyphAdvance;
        }
    }

    private static int GlyphAdvance => (GlyphWidth + GlyphSpacing) * TextScale;

    private void DrawGlyph(char glyph, float x, float y, Color color)
    {
        if (_spriteBatch is null || _pixel is null || !_glyphs.TryGetValue(char.ToUpperInvariant(glyph), out string[]? rows))
        {
            return;
        }

        for (int row = 0; row < GlyphHeight; row++)
        {
            string bits = rows[row];

            for (int column = 0; column < GlyphWidth; column++)
            {
                if (bits[column] != '#')
                {
                    continue;
                }

                _spriteBatch.Draw(
                    _pixel,
                    new Rectangle(
                        (int)(x + (column * TextScale)),
                        (int)(y + (row * TextScale)),
                        TextScale,
                        TextScale),
                    color);
            }
        }
    }

    /// <summary>3x5 font covering the popup alphabet, the digits and the sign.</summary>
    private static Dictionary<char, string[]> CreateGlyphs()
    {
        Dictionary<char, string[]> glyphs = new(50);
        Add(glyphs, ' ', "...", "...", "...", "...", "...");
        Add(glyphs, 'A', ".#.", "#.#", "###", "#.#", "#.#");
        Add(glyphs, 'B', "##.", "#.#", "##.", "#.#", "##.");
        Add(glyphs, 'C', ".##", "#..", "#..", "#..", ".##");
        Add(glyphs, 'D', "##.", "#.#", "#.#", "#.#", "##.");
        Add(glyphs, 'E', "###", "#..", "##.", "#..", "###");
        Add(glyphs, 'F', "###", "#..", "##.", "#..", "#..");
        Add(glyphs, 'G', ".##", "#..", "#.#", "#.#", ".##");
        Add(glyphs, 'H', "#.#", "#.#", "###", "#.#", "#.#");
        Add(glyphs, 'I', "###", ".#.", ".#.", ".#.", "###");
        Add(glyphs, 'J', "..#", "..#", "..#", "#.#", ".#.");
        Add(glyphs, 'K', "#.#", "#.#", "##.", "#.#", "#.#");
        Add(glyphs, 'L', "#..", "#..", "#..", "#..", "###");
        Add(glyphs, 'M', "#.#", "###", "###", "#.#", "#.#");
        Add(glyphs, 'N', "#.#", "###", "#.#", "#.#", "#.#");
        Add(glyphs, 'O', ".#.", "#.#", "#.#", "#.#", ".#.");
        Add(glyphs, 'P', "##.", "#.#", "##.", "#..", "#..");
        Add(glyphs, 'Q', ".#.", "#.#", "#.#", "###", "..#");
        Add(glyphs, 'R', "##.", "#.#", "##.", "#.#", "#.#");
        Add(glyphs, 'S', ".##", "#..", ".#.", "..#", "##.");
        Add(glyphs, 'T', "###", ".#.", ".#.", ".#.", ".#.");
        Add(glyphs, 'U', "#.#", "#.#", "#.#", "#.#", "###");
        Add(glyphs, 'V', "#.#", "#.#", "#.#", "#.#", ".#.");
        Add(glyphs, 'W', "#.#", "#.#", "###", "###", "#.#");
        Add(glyphs, 'X', "#.#", "#.#", ".#.", "#.#", "#.#");
        Add(glyphs, 'Y', "#.#", "#.#", ".#.", ".#.", ".#.");
        Add(glyphs, 'Z', "###", "..#", ".#.", "#..", "###");
        Add(glyphs, '0', "###", "#.#", "#.#", "#.#", "###");
        Add(glyphs, '1', ".#.", "##.", ".#.", ".#.", "###");
        Add(glyphs, '2', "##.", "..#", ".#.", "#..", "###");
        Add(glyphs, '3', "##.", "..#", ".#.", "..#", "##.");
        Add(glyphs, '4', "#.#", "#.#", "###", "..#", "..#");
        Add(glyphs, '5', "###", "#..", "##.", "..#", "##.");
        Add(glyphs, '6', ".##", "#..", "###", "#.#", "###");
        Add(glyphs, '7', "###", "..#", ".#.", ".#.", ".#.");
        Add(glyphs, '8', "###", "#.#", "###", "#.#", "###");
        Add(glyphs, '9', "###", "#.#", "###", "..#", "##.");
        Add(glyphs, '-', "...", "...", "###", "...", "...");
        Add(glyphs, '!', ".#.", ".#.", ".#.", "...", ".#.");
        return glyphs;
    }

    private static void Add(Dictionary<char, string[]> glyphs, char glyph, params string[] rows)
    {
        glyphs[glyph] = rows;
    }
}
