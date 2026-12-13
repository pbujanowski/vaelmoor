using Vaelmoor.Components;

using Xunit;

namespace Vaelmoor.Core.Tests.Components;

public sealed class StatsComponentTests
{
    [Fact]
    public void ConstructorStartsAtLevelOneWithZeroProgress()
    {
        StatsComponent stats = new("Vanguard", DefensiveStyle.ParryBlock);

        Assert.Equal("Vanguard", stats.ClassId);
        Assert.Equal(DefensiveStyle.ParryBlock, stats.DefensiveStyle);
        Assert.Equal(1, stats.Level);
        Assert.Equal(0, stats.CurrentXP);
        Assert.Equal(0, stats.NextLevelXP);
        Assert.Equal(0f, stats.CurrentDread);
    }

    [Fact]
    public void ConstructorStartsWithEmptyPoolsUntilDataIsApplied()
    {
        StatsComponent stats = new("Stalker", DefensiveStyle.Shadowstep);

        Assert.Equal(0, stats.Strength);
        Assert.Equal(0, stats.Dexterity);
        Assert.Equal(0, stats.Vitality);
        Assert.Equal(0, stats.Endurance);
        Assert.Equal(0f, stats.CurrentHealth);
        Assert.Equal(0f, stats.MaxHealth);
        Assert.Equal(0f, stats.CurrentStamina);
        Assert.Equal(0f, stats.MaxStamina);
        Assert.Equal(0f, stats.StaminaRegenRate);
    }

    [Fact]
    public void NullClassIdBecomesEmptyString()
    {
        StatsComponent stats = new(null!, DefensiveStyle.SnapShotDodge);

        Assert.Equal(string.Empty, stats.ClassId);
    }

    [Fact]
    public void DreadRangeIsZeroToOneHundred()
    {
        Assert.Equal(0f, StatsComponent.MaxDread - 100f);
    }
}
