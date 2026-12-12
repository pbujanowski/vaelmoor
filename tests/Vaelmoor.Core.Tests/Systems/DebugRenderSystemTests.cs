using Microsoft.Xna.Framework;

using Vaelmoor.Core;
using Vaelmoor.Systems;

using Xunit;

namespace Vaelmoor.Core.Tests.Systems;

public sealed class DebugRenderSystemTests
{
    [Fact]
    public void MeleeConeHalfAngleComesFromTheDotThreshold()
    {
        Assert.Equal(60f, DebugRenderSystem.MeleeConeHalfAngleDegrees, 3);
    }

    [Fact]
    public void ConeEdgeMatchesTheMeleeDotRule()
    {
        Vector2 facing = Vector2.UnitX;

        Vector2 edge = DebugRenderSystem.GetConeEdge(Vector2.Zero, facing, DebugRenderSystem.MeleeConeHalfAngleDegrees, 10f, 1);

        Assert.Equal(DebugRenderSystem.MeleeConeDotThreshold, Vector2.Dot(Vector2.Normalize(edge), facing), 3);
    }

    [Fact]
    public void ConeEdgesMirrorAroundTheFacing()
    {
        Vector2 left = DebugRenderSystem.GetConeEdge(Vector2.Zero, Vector2.UnitX, 60f, 10f, -1);
        Vector2 right = DebugRenderSystem.GetConeEdge(Vector2.Zero, Vector2.UnitX, 60f, 10f, 1);

        Assert.Equal(5f, left.X, 3);
        Assert.Equal(-8.660f, left.Y, 3);
        Assert.Equal(5f, right.X, 3);
        Assert.Equal(8.660f, right.Y, 3);
    }

    [Fact]
    public void ConeEdgeKeepsTheRequestedLength()
    {
        Vector2 edge = DebugRenderSystem.GetConeEdge(new Vector2(3f, 4f), new Vector2(1f, 1f), 30f, 7f, 1);

        Assert.Equal(7f, Vector2.Distance(new Vector2(3f, 4f), edge), 3);
    }

    [Fact]
    public void ConeEdgeFallsBackToDownForAZeroFacing()
    {
        Vector2 edge = DebugRenderSystem.GetConeEdge(Vector2.Zero, Vector2.Zero, 0f, 10f, 1);

        Assert.Equal(0f, edge.X, 3);
        Assert.Equal(10f, edge.Y, 3);
    }

    [Fact]
    public void NegativeRangeGivesTheOrigin()
    {
        Vector2 edge = DebugRenderSystem.GetConeEdge(new Vector2(5f, 5f), Vector2.UnitX, 45f, -10f, -1);

        Assert.Equal(new Vector2(5f, 5f), edge);
    }

    [Fact]
    public void ArcStartsAndEndsOnTheConeEdges()
    {
        Vector2 origin = new(2f, 3f);
        Vector2 facing = new Vector2(0f, 1f);
        const float HalfAngle = 45f;
        const float Range = 20f;

        Vector2 start = DebugRenderSystem.GetArcPoint(origin, facing, HalfAngle, Range, 0f);
        Vector2 end = DebugRenderSystem.GetArcPoint(origin, facing, HalfAngle, Range, 1f);

        Assert.Equal(DebugRenderSystem.GetConeEdge(origin, facing, HalfAngle, Range, -1), start);
        Assert.Equal(DebugRenderSystem.GetConeEdge(origin, facing, HalfAngle, Range, 1), end);
    }

    [Fact]
    public void ArcMiddlePointSitsOnTheFacing()
    {
        Vector2 middle = DebugRenderSystem.GetArcPoint(Vector2.Zero, Vector2.UnitX, 45f, 10f, 0.5f);

        Assert.Equal(10f, middle.X, 3);
        Assert.Equal(0f, middle.Y, 3);
    }

    [Fact]
    public void ArcClampsTheProgress()
    {
        Vector2 before = DebugRenderSystem.GetArcPoint(Vector2.Zero, Vector2.UnitX, 45f, 10f, -1f);
        Vector2 after = DebugRenderSystem.GetArcPoint(Vector2.Zero, Vector2.UnitX, 45f, 10f, 2f);

        Assert.Equal(DebugRenderSystem.GetConeEdge(Vector2.Zero, Vector2.UnitX, 45f, 10f, -1), before);
        Assert.Equal(DebugRenderSystem.GetConeEdge(Vector2.Zero, Vector2.UnitX, 45f, 10f, 1), after);
    }

    [Fact]
    public void CirclePointsStartRightAndRunClockwise()
    {
        Vector2[] points = new Vector2[4];

        for (int i = 0; i < points.Length; i++)
        {
            points[i] = DebugRenderSystem.GetCirclePoint(Vector2.Zero, 5f, i, points.Length);
        }

        Assert.Equal(new Vector2(5f, 0f), Round(points[0]));
        Assert.Equal(new Vector2(0f, 5f), Round(points[1]));
        Assert.Equal(new Vector2(-5f, 0f), Round(points[2]));
        Assert.Equal(new Vector2(0f, -5f), Round(points[3]));
    }

    [Fact]
    public void CircleClosesWhenTheIndexReachesTheSegmentCount()
    {
        Vector2 first = DebugRenderSystem.GetCirclePoint(Vector2.Zero, 5f, 0, 32);
        Vector2 last = DebugRenderSystem.GetCirclePoint(Vector2.Zero, 5f, 32, 32);

        Assert.Equal(Round(first), Round(last));
    }

    [Fact]
    public void CircleWithNoSegmentsIsTheCenter()
    {
        Vector2 point = DebugRenderSystem.GetCirclePoint(new Vector2(2f, 2f), 5f, 3, 0);

        Assert.Equal(new Vector2(2f, 2f), point);
    }

    [Fact]
    public void CircleRadiusIsTheDistanceFromTheCenter()
    {
        Vector2 point = DebugRenderSystem.GetCirclePoint(new Vector2(10f, -4f), 12f, 7, 32);

        Assert.Equal(12f, Vector2.Distance(new Vector2(10f, -4f), point), 3);
    }

    [Fact]
    public void TrajectoryEndIntegratesTheVelocity()
    {
        Vector2 end = DebugRenderSystem.GetTrajectoryEnd(new Vector2(1f, 2f), new Vector2(10f, -4f), 0.5f);

        Assert.Equal(new Vector2(6f, 0f), end);
    }

    [Fact]
    public void NegativeLifetimeKeepsTheProjectileAtTheStart()
    {
        Vector2 end = DebugRenderSystem.GetTrajectoryEnd(new Vector2(1f, 2f), new Vector2(10f, -4f), -1f);

        Assert.Equal(new Vector2(1f, 2f), end);
    }

    [Fact]
    public void HalfAngleClampsOutOfRangeDotProducts()
    {
        Assert.Equal(0f, DebugRenderSystem.GetHalfAngleDegrees(2f), 3);
        Assert.Equal(180f, DebugRenderSystem.GetHalfAngleDegrees(-2f), 3);
    }

    [Fact]
    public void HalfAngleForAFrontalDotIsSixtyDegrees()
    {
        Assert.Equal(60f, DebugRenderSystem.GetHalfAngleDegrees(0.5f), 3);
        Assert.Equal(90f, DebugRenderSystem.GetHalfAngleDegrees(0f), 3);
    }

    private static Vector2 Round(Vector2 value)
    {
        return new Vector2(MathF.Round(value.X), MathF.Round(value.Y));
    }
}
