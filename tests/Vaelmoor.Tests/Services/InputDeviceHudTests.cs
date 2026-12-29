using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

using Vaelmoor;
using Vaelmoor.Services;
using Vaelmoor.UI;

using Xunit;

namespace Vaelmoor.Tests.Services;

public sealed class InputDeviceHudTests
{
    private static readonly string[] _keyboardPrompts = { "J", "K", "SPACE", "F", "" };
    private static readonly string[] _gamePadPrompts = { "X", "LB", "A / B", "RB", "" };

    private readonly FakeInputSource _source = new();
    private readonly EventBus _events = new();
    private readonly List<InputDeviceChangedEvent> _deviceChanges = new();
    private readonly InputService _service;

    public InputDeviceHudTests()
    {
        _events.Subscribe<InputDeviceChangedEvent>(_deviceChanges.Add);
        _service = new InputService(_source, _events);
    }

    [Fact]
    public void ActiveDeviceStartsOnKeyboard()
    {
        _service.Update();

        Assert.Equal(InputDeviceType.Keyboard, _service.ActiveDevice);
        Assert.Empty(_deviceChanges);
    }

    [Fact]
    public void KeyboardKeySwitchesBackFromTheGamePad()
    {
        _source.GamePad = GamePad(buttons: Buttons.X);
        _service.Update();
        Assert.Equal(InputDeviceType.GamePad, _service.ActiveDevice);

        _source.GamePad = default;
        _source.Keyboard = new KeyboardState(Keys.W);
        _service.Update();

        Assert.Equal(InputDeviceType.Keyboard, _service.ActiveDevice);
        Assert.Equal(2, _deviceChanges.Count);
        Assert.Equal(InputDeviceType.GamePad, _deviceChanges[0].NewDevice);
        Assert.Equal(InputDeviceType.Keyboard, _deviceChanges[1].NewDevice);
    }

    [Fact]
    public void RightStickDeflectionSwitchesToTheGamePad()
    {
        _source.GamePad = GamePad(rightStick: new Vector2(0f, -1f));

        _service.Update();

        Assert.Equal(InputDeviceType.GamePad, _service.ActiveDevice);
        Assert.Single(_deviceChanges);
    }

    [Fact]
    public void StickDeflectionInsideTheDeadZoneKeepsTheKeyboard()
    {
        _source.GamePad = GamePad(thumbStick: new Vector2(InputService.StickDeadZone * 0.5f, 0f));

        _service.Update();

        Assert.Equal(InputDeviceType.Keyboard, _service.ActiveDevice);
        Assert.Empty(_deviceChanges);
    }

    [Fact]
    public void SwitchingBetweenKeyboardAndGamePadAllocatesNothing()
    {
        InputService service = new(_source);
        KeyboardState keyboard = new(Keys.W);
        GamePadState gamePad = GamePad(buttons: Buttons.X);
        _source.Keyboard = keyboard;
        service.Update();
        _source.Keyboard = default;
        _source.GamePad = gamePad;
        service.Update();
        _source.GamePad = default;
        service.Update();

        long before = GC.GetAllocatedBytesForCurrentThread();

        for (int i = 0; i < 100; i++)
        {
            _source.GamePad = gamePad;
            service.Update();

            _source.GamePad = default;
            _source.Keyboard = keyboard;
            service.Update();

            _source.Keyboard = default;
            service.Update();
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, allocated);
        Assert.Equal(InputDeviceType.Keyboard, service.ActiveDevice);
    }

    [Fact]
    public void EverySwitchPublishesExactlyOneEvent()
    {
        for (int i = 0; i < 3; i++)
        {
            _source.GamePad = GamePad(buttons: Buttons.A);
            _service.Update();
            _service.Update();

            _source.GamePad = default;
            _source.Keyboard = new KeyboardState(Keys.A);
            _service.Update();
            _service.Update();

            _source.Keyboard = new KeyboardState();
        }

        Assert.Equal(6, _deviceChanges.Count);
    }

    [Theory]
    [InlineData(Keys.H)]
    public void LegendToggleReadsTheKeyboard(Keys key)
    {
        _source.Keyboard = new KeyboardState(key);
        _service.Update();
        Assert.True(_service.IsLegendTogglePressed);

        _service.Update();
        Assert.False(_service.IsLegendTogglePressed);
    }

    [Fact]
    public void LegendToggleReadsDPadDownWithoutCollidingWithTheDebugToggle()
    {
        _source.GamePad = GamePad(dPadDown: true);
        _service.Update();

        Assert.True(_service.IsLegendTogglePressed);
        Assert.False(_service.IsDebugTogglePressed);

        _source.GamePad = GamePad(buttons: Buttons.Back);
        _service.Update();

        Assert.False(_service.IsLegendTogglePressed);
        Assert.True(_service.IsDebugTogglePressed);
    }

    [Fact]
    public void LegendStartsVisibleAndToggles()
    {
        ControlLegendCache legend = CreateLegend();

        Assert.True(legend.IsLegendVisible);

        legend.ToggleLegendVisible();
        Assert.False(legend.IsLegendVisible);

        legend.ToggleLegendVisible();
        Assert.True(legend.IsLegendVisible);
    }

    [Fact]
    public void LegendPromptsFollowTheActiveDevice()
    {
        ControlLegendCache legend = CreateLegend();

        Assert.Equal(_keyboardPrompts, legend.Badges.ToArray());

        Assert.True(legend.SetDevice(InputDeviceType.GamePad));
        legend.Refresh();

        Assert.Equal(_gamePadPrompts, legend.Badges.ToArray());
        Assert.Equal("Attack", legend.Labels[0]);
        Assert.Equal("Guard / Parry", legend.Labels[1]);
        Assert.Equal("Footwork", legend.Labels[2]);
    }

    [Fact]
    public void SettingTheSameDeviceDoesNotAskForARefresh()
    {
        ControlLegendCache legend = CreateLegend();

        Assert.False(legend.SetDevice(InputDeviceType.Keyboard));
    }

    [Fact]
    public void LanternLabelSwapsWithTheLanternState()
    {
        ControlLegendCache legend = CreateLegend();
        Assert.Equal("Light", legend.Labels[(int)ControlLegendSlot.Lantern]);

        Assert.True(legend.SetLanternLit(true));
        legend.Refresh();

        Assert.Equal("Extinguish", legend.Labels[(int)ControlLegendSlot.Lantern]);
        Assert.False(legend.SetLanternLit(true));
    }

    [Fact]
    public void ContextualRowShowsInteractOnlyWhenAnInteractableIsInReach()
    {
        ControlLegendCache legend = CreateLegend();
        Assert.Equal("", legend.Badges[(int)ControlLegendSlot.Contextual]);
        Assert.Equal("", legend.Labels[(int)ControlLegendSlot.Contextual]);

        Assert.True(legend.SetInteractableInRange(true));
        legend.Refresh();

        Assert.Equal("E", legend.Badges[(int)ControlLegendSlot.Contextual]);
        Assert.Equal("Interact", legend.Labels[(int)ControlLegendSlot.Contextual]);
        Assert.Equal(ControlLegendCache.SlotCount, legend.VisibleSlotCount);

        legend.SetDevice(InputDeviceType.GamePad);
        legend.Refresh();
        Assert.Equal("A", legend.Badges[(int)ControlLegendSlot.Contextual]);

        legend.SetInteractableInRange(false);
        legend.Refresh();
        Assert.Equal("", legend.Badges[(int)ControlLegendSlot.Contextual]);
        Assert.Equal("", legend.Labels[(int)ControlLegendSlot.Contextual]);
        Assert.Equal(ControlLegendCache.SlotCount - 1, legend.VisibleSlotCount);
    }

    [Theory]
    [InlineData(true, 1f)]
    [InlineData(false, ControlLegendCache.HostileAlpha)]
    public void LegendDimsInHostileZones(bool isSafe, float expectedAlpha)
    {
        ControlLegendCache legend = CreateLegend();

        legend.SetZoneSafe(isSafe);

        Assert.Equal(expectedAlpha, legend.Alpha, 3);
    }

    [Theory]
    [InlineData(0f, true)]
    [InlineData(10f, true)]
    [InlineData(10.1f, false)]
    public void IsWithinRangeUsesItsOwnRadius(float distance, bool expected)
    {
        bool inRange = HudRenderer.IsWithinRange(Vector2.Zero, new Vector2(distance, 0f), 10f);

        Assert.Equal(expected, inRange);
    }

    [Fact]
    public void IsWithinRangeRejectsNegativeAndNonFiniteRanges()
    {
        Assert.False(HudRenderer.IsWithinRange(Vector2.Zero, Vector2.Zero, -5f));
        Assert.False(HudRenderer.IsWithinRange(Vector2.Zero, Vector2.Zero, float.NaN));
    }

    [Fact]
    public void AnchorBottomRightSitsInTheCorner()
    {
        Assert.Equal(new Rectangle(1920 - 24 - 300, 1080 - 24 - 200, 300, 200), HudRenderer.AnchorBottomRight(1920, 1080, 300, 200, 24));
    }

    [Fact]
    public void PromptRefreshAndLayoutAllocateNothing()
    {
        ControlLegendCache legend = CreateLegend();

        // Warm every path up before the measured loop.
        legend.SetDevice(InputDeviceType.GamePad);
        legend.Refresh();
        legend.SetDevice(InputDeviceType.Keyboard);
        legend.Refresh();

        for (int slot = 0; slot < ControlLegendCache.SlotCount; slot++)
        {
            _ = HudRenderer.MeasureTextWidth(legend.Badges[slot]);
            _ = HudRenderer.MeasureTextWidth(legend.Labels[slot]);
        }

        _ = HudRenderer.AnchorBottomRight(1920, 1080, 1, 100, HudRenderer.Margin);

        long before = GC.GetAllocatedBytesForCurrentThread();

        for (int i = 0; i < 100; i++)
        {
            legend.SetDevice(i % 2 == 0 ? InputDeviceType.GamePad : InputDeviceType.Keyboard);
            legend.SetLanternLit(i % 2 == 0);
            legend.SetInteractableInRange(i % 3 == 0);
            legend.SetZoneSafe(i % 4 == 0);
            legend.Refresh();

            ReadOnlySpan<string> badges = legend.Badges;
            ReadOnlySpan<string> labels = legend.Labels;
            int width = 0;

            for (int slot = 0; slot < ControlLegendCache.SlotCount; slot++)
            {
                width = Math.Max(width, HudRenderer.MeasureTextWidth(badges[slot]) + HudRenderer.MeasureTextWidth(labels[slot]));
            }

            Rectangle panel = HudRenderer.AnchorBottomRight(1920, 1080, width, 100, HudRenderer.Margin);
            Assert.True(panel.Width > 0);
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(0, allocated);
    }

    [Fact]
    public void LegendRefreshesLabelsOnLocalizationChanged()
    {
        // Load a real directory-backed service so SetLanguage can swap files.
        string dir = Path.Combine(Path.GetTempPath(), "vaelmoor-legend-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "en.json"), """{ "hud.legend.attack": "Attack", "hud.legend.guard": "Guard", "hud.legend.footwork": "Footwork", "hud.legend.lantern.light": "Light", "hud.legend.lantern.extinguish": "Extinguish", "hud.legend.interact": "Interact" }""");
            File.WriteAllText(Path.Combine(dir, "pl.json"), """{ "hud.legend.attack": "Atak", "hud.legend.guard": "Blok", "hud.legend.footwork": "Wykrok", "hud.legend.lantern.light": "Zapal", "hud.legend.lantern.extinguish": "Zgas", "hud.legend.interact": "Interakcja" }""");
            LocalizationService localization = LocalizationService.Load(dir, "en");
            using ControlLegendCache legend = new(localization);
            Assert.Equal("Attack", legend.Labels[0]);

            Assert.True(localization.SetLanguage("pl"));

            Assert.Equal("pl", localization.Language);
            Assert.Equal("Atak", legend.Labels[0]);
            Assert.Equal("Zapal", legend.Labels[(int)ControlLegendSlot.Lantern]);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void RumblePulseDecaysAndZeroesTheMotors()
    {
        _source.GamePad = GamePad(buttons: Buttons.X);
        _service.Update();
        Assert.Equal(InputDeviceType.GamePad, _service.ActiveDevice);

        _events.Publish(new DamageDealtEvent(1, 2, 5f, isCrit: false, Vector2.Zero));
        _service.Update(0.03f);

        Assert.Equal(InputService.LightHitLowFrequency, _service.RumbleLowFrequency, 3);
        Assert.Equal(InputService.LightHitHighFrequency, _service.RumbleHighFrequency, 3);
        Assert.Equal(InputService.LightHitDuration - 0.03f, _service.RumbleTimer, 3);
        Assert.True(_service.IsRumbleActive);

        _service.Update(0.2f);

        Assert.Equal(0f, _service.RumbleTimer);
        Assert.Equal(0f, _service.RumbleLowFrequency);
        Assert.Equal(0f, _service.RumbleHighFrequency);
        Assert.False(_service.IsRumbleActive);
    }

    [Fact]
    public void HeavyAndCriticalHitsUseTheStrongerPulse()
    {
        _events.Publish(new DamageDealtEvent(1, 2, InputService.HeavyHitThreshold, isCrit: false, Vector2.Zero));

        Assert.Equal(InputService.HeavyHitLowFrequency, _service.RumbleLowFrequency, 3);
        Assert.Equal(InputService.HeavyHitHighFrequency, _service.RumbleHighFrequency, 3);
        Assert.Equal(InputService.HeavyHitDuration, _service.RumbleTimer, 3);
    }

    [Fact]
    public void StrongerPulseOverridesWeakerActivePulse()
    {
        _events.Publish(new DamageDealtEvent(1, 2, 5f, isCrit: false, Vector2.Zero));
        _events.Publish(new ParrySuccessEvent(1, 2));

        Assert.Equal(InputService.ParryLowFrequency, _service.RumbleLowFrequency, 3);
        Assert.Equal(InputService.ParryHighFrequency, _service.RumbleHighFrequency, 3);
        Assert.Equal(InputService.ParryDuration, _service.RumbleTimer, 3);

        _events.Publish(new DamageDealtEvent(1, 2, 5f, isCrit: false, Vector2.Zero));

        Assert.Equal(InputService.ParryLowFrequency, _service.RumbleLowFrequency, 3);
        Assert.Equal(InputService.ParryDuration, _service.RumbleTimer, 3);
    }

    [Fact]
    public void PlayerEventsUseTunedPulses()
    {
        _events.Publish(new PlayerDamagedEvent(1, 10f, Vector2.Zero));
        Assert.Equal(InputService.PlayerDamagedLowFrequency, _service.RumbleLowFrequency, 3);
        Assert.Equal(InputService.PlayerDamagedDuration, _service.RumbleTimer, 3);

        _events.Publish(new BossPhaseChangedEvent(9, 2));
        Assert.Equal(InputService.BossPhaseLowFrequency, _service.RumbleLowFrequency, 3);
        Assert.Equal(InputService.BossPhaseDuration, _service.RumbleTimer, 3);

        _events.Publish(new PlayerDiedEvent(1, 0, 0, Vector2.Zero));
        Assert.Equal(InputService.BossPhaseHighFrequency, _service.RumbleHighFrequency, 3);
    }

    [Fact]
    public void DisablingVibrationZeroesTheMotors()
    {
        string path = Path.Combine(Path.GetTempPath(), "vaelmoor-rumble-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            SettingsService settings = new(new Vaelmoor.Models.GameSettings(), path);
            _service.Settings = settings;
            _source.GamePad = GamePad(buttons: Buttons.X);
            _service.Update();

            _events.Publish(new PlayerDamagedEvent(1, 10f, Vector2.Zero));
            _service.Update(0.01f);
            Assert.True(_service.IsRumbleActive);

            settings.SetVibrationEnabled(false);
            _service.Update(0.01f);

            Assert.Equal(0f, _service.RumbleTimer);
            Assert.Equal(0f, _service.RumbleLowFrequency);
            Assert.Equal(0f, _service.RumbleHighFrequency);
            Assert.False(_service.IsRumbleActive);
            Assert.False(Vaelmoor.Models.GameSettings.Load(path).VibrationEnabled);
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    [Fact]
    public void RumbleUpdateAllocatesNothing()
    {
        _source.GamePad = GamePad(buttons: Buttons.X);
        _service.Update();
        _events.Publish(new DamageDealtEvent(1, 2, 5f, isCrit: false, Vector2.Zero));
        _service.Update(0.01f);

        long before = GC.GetAllocatedBytesForCurrentThread();

        for (int i = 0; i < 100; i++)
        {
            if (_service.RumbleTimer <= 0.001f)
            {
                _events.Publish(new DamageDealtEvent(1, 2, 5f, isCrit: false, Vector2.Zero));
            }

            _service.Update(0.001f);
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(0, allocated);
    }

    private static ControlLegendCache CreateLegend()
    {
        LocalizationService localization = new(new Dictionary<string, string>
        {
            ["hud.legend.attack"] = "Attack",
            ["hud.legend.guard"] = "Guard / Parry",
            ["hud.legend.footwork"] = "Footwork",
            ["hud.legend.lantern.light"] = "Light",
            ["hud.legend.lantern.extinguish"] = "Extinguish",
            ["hud.legend.interact"] = "Interact",
        });

        return new ControlLegendCache(localization);
    }

    private static GamePadState GamePad(Vector2 thumbStick = default, Vector2 rightStick = default, Buttons buttons = Buttons.None, bool dPadDown = false)
    {
        return new GamePadState(
            new GamePadThumbSticks(thumbStick, rightStick),
            new GamePadTriggers(),
            new GamePadButtons(buttons),
            new GamePadDPad(ButtonState.Released, dPadDown ? ButtonState.Pressed : ButtonState.Released, ButtonState.Released, ButtonState.Released));
    }

    private sealed class FakeInputSource : IInputSource
    {
        public KeyboardState Keyboard { get; set; }

        public MouseState Mouse { get; set; }

        public GamePadState GamePad { get; set; }

        public InputSnapshot Poll()
        {
            return new InputSnapshot
            {
                Keyboard = Keyboard,
                Mouse = Mouse,
                GamePad = GamePad,
            };
        }
    }
}
