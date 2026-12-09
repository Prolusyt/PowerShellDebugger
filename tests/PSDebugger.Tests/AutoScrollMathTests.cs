using PSDebugger.Core.Editing;
using Xunit;

namespace PSDebugger.Tests;

public class AutoScrollMathTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    [InlineData(-12)]
    public void Dead_zone_does_not_scroll(double offset) => Assert.Equal(0, AutoScrollMath.Speed(offset));

    [Fact]
    public void Direction_follows_the_mouse()
    {
        Assert.True(AutoScrollMath.Speed(50) > 0);
        Assert.True(AutoScrollMath.Speed(-50) < 0);
        Assert.Equal(AutoScrollMath.Speed(80), -AutoScrollMath.Speed(-80));
    }

    [Fact]
    public void Further_away_is_faster_and_capped()
    {
        double near = AutoScrollMath.Speed(30), mid = AutoScrollMath.Speed(150), far = AutoScrollMath.Speed(400);
        Assert.True(near < mid && mid < far);
        Assert.True(mid > 1000, $"150 px from the origin should scroll fast, was {mid} px/s");
        Assert.Equal(AutoScrollMath.MaxSpeed, AutoScrollMath.Speed(100000));
        Assert.Equal(0, AutoScrollMath.Speed(double.NaN));
    }

    [Fact]
    public void Velocity_and_dead_zone_per_axis()
    {
        var (x, y) = AutoScrollMath.Velocity(3, 100);
        Assert.Equal(0, x);
        Assert.True(y > 0);
        Assert.False(AutoScrollMath.LeftDeadZone(5, -8));
        Assert.True(AutoScrollMath.LeftDeadZone(0, 20));
    }
}
