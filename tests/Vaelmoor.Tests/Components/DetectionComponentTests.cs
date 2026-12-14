using Vaelmoor.Components;

using Xunit;

namespace Vaelmoor.Tests.Components;

public sealed class DetectionComponentTests
{
    [Fact]
    public void ConstructorStartsUnawareWithTheDefaultCone()
    {
        DetectionComponent detection = new(visionRange: 300f, hearingRange: 120f);

        Assert.Equal(300f, detection.VisionRange);
        Assert.Equal(120f, detection.HearingRange);
        Assert.Equal(DetectionComponent.DefaultVisionAngleDot, detection.VisionAngleDot);
        Assert.Equal(0f, detection.AwarenessMeter);
        Assert.Null(detection.SuspectedTargetId);
        Assert.False(detection.IsFullyAware);
    }

    [Theory]
    [InlineData(-10f, -5f)]
    [InlineData(0f, 0f)]
    public void NegativeRangesAreClampedToZero(float visionRange, float hearingRange)
    {
        DetectionComponent detection = new(visionRange, hearingRange);

        Assert.Equal(MathF.Max(visionRange, 0f), detection.VisionRange);
        Assert.Equal(MathF.Max(hearingRange, 0f), detection.HearingRange);
    }

    [Fact]
    public void AwarenessIsFullAtOneHundred()
    {
        DetectionComponent detection = new(100f, 0f);

        detection.AwarenessMeter = DetectionComponent.MaxAwareness;

        Assert.Equal(100f, DetectionComponent.MaxAwareness);
        Assert.True(detection.IsFullyAware);
    }

    [Fact]
    public void DefaultConeMatchesTheAgentsFrontalCone()
    {
        Assert.Equal(0.5f, DetectionComponent.DefaultVisionAngleDot);
    }
}
