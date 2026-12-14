using Vaelmoor.Components;

using Xunit;

namespace Vaelmoor.Tests.Components;

public sealed class StealthComponentTests
{
    [Fact]
    public void ConstructorStartsStandingWithAnUnlitLantern()
    {
        StealthComponent stealth = new();

        Assert.False(stealth.IsCrouching);
        Assert.False(stealth.IsLanternLit);
        Assert.Equal(StealthComponent.IdleNoiseLevel, stealth.NoiseLevel);
        Assert.Equal(StealthComponent.LanternUnlitVisibilityMultiplier, stealth.VisibilityMultiplier);
    }

    [Fact]
    public void ConstructorCanStartWithALitLantern()
    {
        StealthComponent stealth = new(isLanternLit: true);

        Assert.False(stealth.IsCrouching);
        Assert.True(stealth.IsLanternLit);
        Assert.Equal(StealthComponent.LanternLitVisibilityMultiplier, stealth.VisibilityMultiplier);
    }

    [Fact]
    public void TuningConstantsMatchTheDesignPillars()
    {
        Assert.Equal(0.6f, StealthComponent.CrouchSpeedMultiplier);
        Assert.Equal(0.5f, StealthComponent.CrouchVisibilityMultiplier);
        Assert.Equal(2.0f, StealthComponent.LanternLitVisibilityMultiplier);
        Assert.Equal(0.6f, StealthComponent.LanternUnlitVisibilityMultiplier);
        Assert.Equal(0.5f, StealthComponent.CrouchNoiseMultiplier);
    }
}
