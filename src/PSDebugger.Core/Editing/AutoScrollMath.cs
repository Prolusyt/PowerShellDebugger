namespace PSDebugger.Core.Editing;

/// <summary>
/// Speed curve for middle-click auto-scroll (as in browsers): the further the mouse is from the point where the
/// middle button was pressed, the faster it scrolls. Pure math, no UI, so it can be unit-tested.
/// </summary>
public static class AutoScrollMath
{
    /// <summary>Distance in pixels around the origin in which nothing scrolls.</summary>
    public const double DeadZone = 12;

    /// <summary>Upper limit in pixels per second (about 30 screens per second, still controllable).</summary>
    public const double MaxSpeed = 20000;

    /// <summary>Scroll speed in pixels per second along one axis for the given mouse offset from the origin.</summary>
    public static double Speed(double offset)
    {
        double d = Math.Abs(offset) - DeadZone;
        if (d <= 0 || double.IsNaN(d)) return 0;
        // gentle near the origin, fast further away: linear + quadratic part
        double v = d * 8 + d * d * 0.06;
        return Math.Sign(offset) * Math.Min(v, MaxSpeed);
    }

    /// <summary>Velocity (pixels per second) for an offset of the mouse from the origin.</summary>
    public static (double X, double Y) Velocity(double dx, double dy) => (Speed(dx), Speed(dy));

    /// <summary>True when the mouse has left the dead zone (used to tell "hold and drag" from "click and move").</summary>
    public static bool LeftDeadZone(double dx, double dy) => Math.Abs(dx) > DeadZone || Math.Abs(dy) > DeadZone;
}
