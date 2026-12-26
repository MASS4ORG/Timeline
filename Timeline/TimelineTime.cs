namespace MASS4.Timeline;

/// <summary>A normalized rational number of seconds.</summary>
public readonly struct TimelineTime : IComparable<TimelineTime>, IEquatable<TimelineTime>
{
    readonly long denominator;
    /// <summary>Gets the numerator in seconds.</summary>
    public long Numerator { get; }
    /// <summary>Gets the positive denominator.</summary>
    public long Denominator => denominator == 0 ? 1 : denominator;
    /// <summary>Gets zero seconds.</summary>
    public static TimelineTime Zero => default;
    /// <summary>Gets an approximate number of seconds.</summary>
    public double TotalSeconds => (double)Numerator / Denominator;

    /// <summary>Creates a normalized rational time.</summary>
    public TimelineTime(long numerator, long denominator) : this((Int128)numerator, denominator) { }

    // A product of two 64-bit values, and a sum of two such products, always fit in 128 bits.
    TimelineTime(Int128 numerator, Int128 denominator)
    {
        if (denominator == 0)
        {
            throw new DivideByZeroException();
        }

        if (denominator < 0) { numerator = -numerator; denominator = -denominator; }
        var gcd = GreatestCommonDivisor((UInt128)Int128.Abs(numerator), (UInt128)denominator);
        if (gcd > 1) { numerator /= gcd; denominator /= gcd; }
        Numerator = checked((long)numerator);
        this.denominator = checked((long)denominator);
    }

    static Int128 GreatestCommonDivisor(UInt128 a, UInt128 b)
    {
        while (b > ulong.MaxValue)
        {
            (a, b) = (b, a % b);
        }
        if (b == 0)
        {
            return (Int128)a;
        }

        var x = (ulong)b;
        var y = (ulong)(a % b);
        while (y != 0)
        {
            (x, y) = (y, x % y);
        }
        return x;
    }

    /// <summary>Converts seconds to the nearest nanosecond.</summary>
    public static TimelineTime FromSeconds(double seconds) => !double.IsFinite(seconds)
            ? throw new ArgumentOutOfRangeException(nameof(seconds))
            : new TimelineTime(checked((long)Math.Round(seconds * 1_000_000_000, MidpointRounding.ToEven)),
                1_000_000_000);

    /// <summary>Compares two exact times.</summary>
    public int CompareTo(TimelineTime other)
        => ((Int128)Numerator * other.Denominator).CompareTo((Int128)other.Numerator * Denominator);
    /// <summary>Tests exact equality.</summary>
    public bool Equals(TimelineTime other) => Numerator == other.Numerator && Denominator == other.Denominator;
    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is TimelineTime other && Equals(other);
    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Numerator, Denominator);
    /// <summary>Adds exact times.</summary>
    public static TimelineTime operator +(TimelineTime a, TimelineTime b)
        => new((Int128)a.Numerator * b.Denominator + (Int128)b.Numerator * a.Denominator,
            (Int128)a.Denominator * b.Denominator);
    /// <summary>Subtracts exact times.</summary>
    public static TimelineTime operator -(TimelineTime a, TimelineTime b)
        => new((Int128)a.Numerator * b.Denominator - (Int128)b.Numerator * a.Denominator,
            (Int128)a.Denominator * b.Denominator);
    /// <summary>Scales a time by a rational factor.</summary>
    public TimelineTime Scale(long numerator, long denominator) => new((Int128)Numerator * numerator,
        (Int128)Denominator * denominator);
    /// <summary>Tests exact equality.</summary>
    public static bool operator ==(TimelineTime a, TimelineTime b) => a.Equals(b);
    /// <summary>Tests exact inequality.</summary>
    public static bool operator !=(TimelineTime a, TimelineTime b) => !a.Equals(b);
    /// <summary>Tests time ordering.</summary>
    public static bool operator <(TimelineTime a, TimelineTime b) => a.CompareTo(b) < 0;
    /// <summary>Tests time ordering.</summary>
    public static bool operator >(TimelineTime a, TimelineTime b) => a.CompareTo(b) > 0;
    /// <summary>Tests time ordering.</summary>
    public static bool operator <=(TimelineTime a, TimelineTime b) => a.CompareTo(b) <= 0;
    /// <summary>Tests time ordering.</summary>
    public static bool operator >=(TimelineTime a, TimelineTime b) => a.CompareTo(b) >= 0;
}

/// <summary>A half-open range of timeline time.</summary>
public readonly record struct TimelineRange
{
    /// <summary>Gets the inclusive start.</summary>
    public TimelineTime Start { get; }
    /// <summary>Gets the nonnegative duration.</summary>
    public TimelineTime Duration { get; }
    /// <summary>Gets the exclusive end.</summary>
    public TimelineTime End => Start + Duration;
    /// <summary>Creates a range from its start and duration.</summary>
    public TimelineRange(TimelineTime start, TimelineTime duration)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(duration, TimelineTime.Zero);

        Start = start;
        Duration = duration;
        _ = End;
    }
    /// <summary>Tests whether a time is inside this range.</summary>
    public bool Contains(TimelineTime time) => time >= Start && time < End;
    /// <summary>Tests whether two ranges have a nonempty intersection.</summary>
    public bool Overlaps(TimelineRange other) => Duration > TimelineTime.Zero && other.Duration > TimelineTime.Zero
        && Start < other.End && other.Start < End;
}

/// <summary>A rational number of frames per second.</summary>
public readonly record struct TimelineFrameRate
{
    /// <summary>Gets the positive frame-rate numerator.</summary>
    public long Numerator { get; }
    /// <summary>Gets the positive frame-rate denominator.</summary>
    public long Denominator { get; }
    /// <summary>Creates a positive frame rate.</summary>
    public TimelineFrameRate(long numerator, long denominator = 1)
    {
        if (numerator <= 0 || denominator <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(numerator));
        }

        var normalized = new TimelineTime(numerator, denominator);
        Numerator = normalized.Numerator;
        Denominator = normalized.Denominator;
    }
    /// <summary>Converts a frame index to exact time.</summary>
    public TimelineTime AtFrame(long frame) => Numerator <= 0 || Denominator <= 0
        ? throw new InvalidOperationException("The frame rate is not initialized.")
        : new TimelineTime(Denominator, Numerator).Scale(frame, 1);
}
