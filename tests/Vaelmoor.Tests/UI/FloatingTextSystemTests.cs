using Microsoft.Xna.Framework;

using Vaelmoor;
using Vaelmoor.Components;
using Vaelmoor.Services;
using Vaelmoor.UI;

using Xunit;

namespace Vaelmoor.Tests.UI;

public sealed class FloatingTextSystemTests
{
    private readonly EntityManager _entities = new();
    private readonly EventBus _events = new();

    [Fact]
    public void DamageEventSpawnsARisingDamagePopup()
    {
        int target = CreateEntity(new Vector2(200f, 120f));
        using FloatingTextSystem system = new(_entities, _events);

        _events.Publish(new DamageDealtEvent(1, target, 24.4f, isCrit: false, Vector2.UnitX));

        Assert.Equal(1, system.ActiveCount);
        FloatingText popup = Assert.Single(ActivePopups(system));
        Assert.Equal(FloatingTextKind.Damage, popup.Kind);
        Assert.Equal(24, popup.Amount);
        Assert.Equal(200f - FloatingTextSystem.HorizontalJitter, popup.Position.X, 3);
        Assert.Equal(120f - FloatingTextSystem.SpawnHeightOffset, popup.Position.Y, 3);
        Assert.Equal(-FloatingTextSystem.RiseSpeed, popup.Velocity.Y, 3);
        Assert.Equal(FloatingTextSystem.PopupLifetime, popup.Remaining, 3);
    }

    [Fact]
    public void UpdateRaisesThePopupAndKeepsTheJitter()
    {
        int target = CreateEntity(new Vector2(100f, 100f));
        using FloatingTextSystem system = new(_entities, _events);

        _events.Publish(new DamageDealtEvent(1, target, 10f, isCrit: false, Vector2.UnitY));
        system.Update(0.1f);

        FloatingText popup = Assert.Single(ActivePopups(system));
        Assert.Equal(100f - FloatingTextSystem.HorizontalJitter, popup.Position.X, 3);
        Assert.Equal(
            100f - FloatingTextSystem.SpawnHeightOffset - (FloatingTextSystem.RiseSpeed * 0.1f),
            popup.Position.Y,
            3);
        Assert.Equal(FloatingTextSystem.PopupLifetime - 0.1f, popup.Remaining, 3);
    }

    [Fact]
    public void CritFlagAddsACritTagNextToTheNumber()
    {
        int target = CreateEntity(Vector2.Zero);
        using FloatingTextSystem system = new(_entities, _events);

        _events.Publish(new DamageDealtEvent(1, target, 40f, isCrit: true, Vector2.UnitX));

        Assert.Equal(2, system.ActiveCount);
        Assert.Contains(ActivePopups(system), popup => popup.Kind == FloatingTextKind.Damage);
        Assert.Contains(ActivePopups(system), popup => popup.Kind == FloatingTextKind.Crit);
    }

    [Fact]
    public void BackstabEventSpawnsTheBackstabTag()
    {
        int target = CreateEntity(new Vector2(50f, 60f));
        using FloatingTextSystem system = new(_entities, _events);

        _events.Publish(new BackstabEvent(1, target));

        FloatingText popup = Assert.Single(ActivePopups(system));
        Assert.Equal(FloatingTextKind.Backstab, popup.Kind);
        Assert.Equal(50f - FloatingTextSystem.HorizontalJitter, popup.Position.X, 3);
    }

    [Fact]
    public void ParrySpawnsTheParryTag()
    {
        int defender = CreateEntity(Vector2.Zero);
        using FloatingTextSystem system = new(_entities, _events);

        _events.Publish(new HitDefendedEvent(defender, 2, DefenseOutcome.Parried));

        Assert.Equal(FloatingTextKind.Parry, Assert.Single(ActivePopups(system)).Kind);
    }

    [Fact]
    public void EvadeSpawnsTheDodgeTag()
    {
        int defender = CreateEntity(Vector2.Zero);
        using FloatingTextSystem system = new(_entities, _events);

        _events.Publish(new HitDefendedEvent(defender, 2, DefenseOutcome.Evaded));

        Assert.Equal(FloatingTextKind.Dodge, Assert.Single(ActivePopups(system)).Kind);
    }

    [Fact]
    public void BlockedHitSpawnsNoTagBecauseTheDamageNumberIsShown()
    {
        int defender = CreateEntity(Vector2.Zero);
        using FloatingTextSystem system = new(_entities, _events);

        _events.Publish(new HitDefendedEvent(defender, 2, DefenseOutcome.Blocked));

        Assert.Equal(0, system.ActiveCount);
    }

    [Fact]
    public void DreadMaxEventSpawnsTheDreadMaxTag()
    {
        using FloatingTextSystem system = new(_entities, _events);

        _events.Publish(new DreadMaxReachedEvent(7, new Vector2(300f, 400f)));

        FloatingText popup = Assert.Single(ActivePopups(system));
        Assert.Equal(FloatingTextKind.DreadMax, popup.Kind);
        Assert.Equal(300f - FloatingTextSystem.HorizontalJitter, popup.Position.X, 3);
        Assert.Equal(400f - FloatingTextSystem.SpawnHeightOffset, popup.Position.Y, 3);
    }

    [Theory]
    [InlineData(LanternUnavailableReason.NotEquipped, FloatingTextKind.LanternNotEquipped)]
    [InlineData(LanternUnavailableReason.NoOil, FloatingTextKind.LanternNoOil)]
    public void LanternUnavailableEventSpawnsTheMatchingWarning(
        LanternUnavailableReason reason,
        FloatingTextKind expectedKind)
    {
        using FloatingTextSystem system = new(_entities, _events);

        _events.Publish(new LanternUnavailableEvent(7, new Vector2(300f, 400f), reason));

        FloatingText popup = Assert.Single(ActivePopups(system));
        Assert.Equal(expectedKind, popup.Kind);
        Assert.Equal(300f - FloatingTextSystem.HorizontalJitter, popup.Position.X, 3);
        Assert.Equal(400f - FloatingTextSystem.SpawnHeightOffset, popup.Position.Y, 3);
    }

    [Fact]
    public void DamageOnAnEntityWithoutATransformIsIgnored()
    {
        using FloatingTextSystem system = new(_entities, _events);

        _events.Publish(new DamageDealtEvent(1, 999, 10f, isCrit: false, Vector2.UnitX));

        Assert.Equal(0, system.ActiveCount);
    }

    [Fact]
    public void PopupsExpireAfterTheirLifetime()
    {
        int target = CreateEntity(Vector2.Zero);
        using FloatingTextSystem system = new(_entities, _events);
        _events.Publish(new DamageDealtEvent(1, target, 5f, isCrit: false, Vector2.UnitX));

        system.Update(FloatingTextSystem.PopupLifetime);

        Assert.Equal(0, system.ActiveCount);
        Assert.False(system.Popups[0].Active);
        Assert.Equal(0f, FloatingTextSystem.GetOpacity(system.Popups[0]));
    }

    [Fact]
    public void NegativeDeltaIsTreatedAsZero()
    {
        int target = CreateEntity(Vector2.Zero);
        using FloatingTextSystem system = new(_entities, _events);
        _events.Publish(new DamageDealtEvent(1, target, 5f, isCrit: false, Vector2.UnitX));

        system.Update(-1f);

        FloatingText popup = Assert.Single(ActivePopups(system));
        Assert.Equal(FloatingTextSystem.PopupLifetime, popup.Remaining, 3);
    }

    [Fact]
    public void ThePoolNeverGrowsBeyondItsCapacity()
    {
        int target = CreateEntity(Vector2.Zero);
        using FloatingTextSystem system = new(_entities, _events);

        for (int i = 0; i < FloatingTextSystem.MaxPopups + 10; i++)
        {
            _events.Publish(new DamageDealtEvent(1, target, 3f, isCrit: false, Vector2.UnitX));
        }

        Assert.Equal(FloatingTextSystem.MaxPopups, system.ActiveCount);
        Assert.Equal(FloatingTextSystem.MaxPopups, system.Popups.Length);
    }

    [Fact]
    public void DisposeUnsubscribesEveryHandler()
    {
        int target = CreateEntity(Vector2.Zero);
        FloatingTextSystem system = new(_entities, _events);

        system.Dispose();
        _events.Publish(new DamageDealtEvent(1, target, 10f, isCrit: false, Vector2.UnitX));
        _events.Publish(new BackstabEvent(1, target));
        _events.Publish(new HitDefendedEvent(target, 2, DefenseOutcome.Parried));
        _events.Publish(new DreadMaxReachedEvent(target, Vector2.Zero));

        Assert.Equal(0, system.ActiveCount);
    }

    [Fact]
    public void TagLabelsUseTheirLocalizationKeys()
    {
        Assert.Equal(FloatingTextSystem.CritLocalizationKey, FloatingTextSystem.GetTagLabel(FloatingTextKind.Crit));
        Assert.Equal(FloatingTextSystem.BackstabLocalizationKey, FloatingTextSystem.GetTagLabel(FloatingTextKind.Backstab));
        Assert.Equal(FloatingTextSystem.ParryLocalizationKey, FloatingTextSystem.GetTagLabel(FloatingTextKind.Parry));
        Assert.Equal(FloatingTextSystem.DodgeLocalizationKey, FloatingTextSystem.GetTagLabel(FloatingTextKind.Dodge));
        Assert.Equal(FloatingTextSystem.DreadMaxLocalizationKey, FloatingTextSystem.GetTagLabel(FloatingTextKind.DreadMax));
        Assert.Equal(string.Empty, FloatingTextSystem.GetTagLabel(FloatingTextKind.Damage));
    }

    [Theory]
    [InlineData(24.4f, 24)]
    [InlineData(24.6f, 25)]
    [InlineData(0.2f, 1)]
    [InlineData(-5f, 1)]
    [InlineData(float.NaN, 1)]
    [InlineData(float.PositiveInfinity, 1)]
    public void DisplayDamageRoundsAndFloorsAtOne(float amount, int expected)
    {
        Assert.Equal(expected, FloatingTextSystem.GetDisplayDamage(amount));
    }

    [Fact]
    public void OpacityFadesFromFullToOneStepBeforeTheEnd()
    {
        FloatingText text = new()
        {
            Active = true,
            Remaining = FloatingTextSystem.PopupLifetime * 0.5f,
            Lifetime = FloatingTextSystem.PopupLifetime,
        };

        Assert.Equal(0.5f, FloatingTextSystem.GetOpacity(text), 3);
        text.Remaining = FloatingTextSystem.PopupLifetime * 2f;
        Assert.Equal(1f, FloatingTextSystem.GetOpacity(text), 3);
        text.Active = false;
        Assert.Equal(0f, FloatingTextSystem.GetOpacity(text), 3);
    }

    [Fact]
    public void TagLabelsComeFromTheLocalizationServiceWhenOneIsGiven()
    {
        LocalizationService localization = new(new Dictionary<string, string>
        {
            [FloatingTextSystem.CritLocalizationKey] = "KRYT!",
            [FloatingTextSystem.BackstabLocalizationKey] = "CIOS W PLECY!",
            [FloatingTextSystem.ParryLocalizationKey] = "ODBICIE!",
            [FloatingTextSystem.DodgeLocalizationKey] = "UNIK!",
            [FloatingTextSystem.DreadMaxLocalizationKey] = "GROZA MAX",
        });

        using FloatingTextSystem system = new(_entities, _events, camera: null, graphicsDevice: null, localization);

        Assert.Equal("KRYT!", system.GetLabel(FloatingTextKind.Crit));
        Assert.Equal("CIOS W PLECY!", system.GetLabel(FloatingTextKind.Backstab));
        Assert.Equal("ODBICIE!", system.GetLabel(FloatingTextKind.Parry));
        Assert.Equal("UNIK!", system.GetLabel(FloatingTextKind.Dodge));
        Assert.Equal("GROZA MAX", system.GetLabel(FloatingTextKind.DreadMax));
        Assert.Equal(string.Empty, system.GetLabel(FloatingTextKind.Damage));
    }

    [Fact]
    public void WithoutALocalizationServiceTheTagsFallBackToTheirKeys()
    {
        using FloatingTextSystem system = new(_entities, _events);

        Assert.Equal(FloatingTextSystem.CritLocalizationKey, system.GetLabel(FloatingTextKind.Crit));
        Assert.Equal(FloatingTextSystem.DreadMaxLocalizationKey, system.GetLabel(FloatingTextKind.DreadMax));
    }

    [Fact]
    public void EveryTagKindHasALocalizationKeyAndDamageHasNone()
    {
        Assert.Equal(FloatingTextSystem.CritLocalizationKey, FloatingTextSystem.GetLocalizationKey(FloatingTextKind.Crit));
        Assert.Equal(FloatingTextSystem.BackstabLocalizationKey, FloatingTextSystem.GetLocalizationKey(FloatingTextKind.Backstab));
        Assert.Equal(FloatingTextSystem.ParryLocalizationKey, FloatingTextSystem.GetLocalizationKey(FloatingTextKind.Parry));
        Assert.Equal(FloatingTextSystem.DodgeLocalizationKey, FloatingTextSystem.GetLocalizationKey(FloatingTextKind.Dodge));
        Assert.Equal(FloatingTextSystem.DreadMaxLocalizationKey, FloatingTextSystem.GetLocalizationKey(FloatingTextKind.DreadMax));
        Assert.Equal(string.Empty, FloatingTextSystem.GetLocalizationKey(FloatingTextKind.Damage));
    }

    [Theory]
    [InlineData('A')]
    [InlineData('z')]
    [InlineData('W')]
    [InlineData('L')]
    [InlineData('U')]
    [InlineData('7')]
    [InlineData('-')]
    [InlineData('!')]
    [InlineData(' ')]
    public void TheBuiltInFontCanRenderEveryShippedTagCharacter(char glyph)
    {
        Assert.True(FloatingTextSystem.CanRender(glyph), $"The font cannot draw '{glyph}'.");
    }

    [Fact]
    public void AHeadlessSystemDrawsNothing()
    {
        using FloatingTextSystem system = new(_entities, _events);

        Assert.True(system.IsHeadless);
        system.Draw();
    }

    [Fact]
    public void LabelsRefreshOnLocalizationChanged()
    {
        string dir = Path.Combine(Path.GetTempPath(), "vaelmoor-float-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "en.json"), """{ "combat.text.crit": "CRIT!" }""");
            File.WriteAllText(Path.Combine(dir, "pl.json"), """{ "combat.text.crit": "KRYT!" }""");
            LocalizationService localization = LocalizationService.Load(dir, "en");
            using FloatingTextSystem system = new(_entities, _events, camera: null, graphicsDevice: null, localization);
            Assert.Equal("CRIT!", system.GetLabel(FloatingTextKind.Crit));

            Assert.True(localization.SetLanguage("pl"));

            Assert.Equal("KRYT!", system.GetLabel(FloatingTextKind.Crit));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private int CreateEntity(Vector2 position)
    {
        int entity = _entities.CreateEntity();
        _entities.AddComponent(entity, new TransformComponent(position));
        return entity;
    }

    private static List<FloatingText> ActivePopups(FloatingTextSystem system)
    {
        List<FloatingText> active = new();

        foreach (FloatingText popup in system.Popups)
        {
            if (popup.Active)
            {
                active.Add(popup);
            }
        }

        return active;
    }
}
