using System.Globalization;

namespace OpenTaan.Protocol;

/// <summary>A date and time as the client keeps one: a day and a time of day, packed in 32 bits.</summary>
/// <remarks>
/// <para>
/// The low 16 bits count days from 1 January 1900, and the high 16 bits count steps of
/// <see cref="SecondsPerStep"/> seconds from midnight. The client orders two of them by
/// the day first and the time of day second, so packed values do not order as numbers
/// do; <see cref="CompareTo"/> orders them as the client does.
/// </para>
/// <para>
/// One value, every bit set, is <see cref="Never"/>: a time that never comes, which an
/// item that never expires carries. No other value may have a time of day past the end
/// of its day.
/// </para>
/// <para>
/// The value names no time zone. The client compares the times it is sent with the
/// time it was sent when it connected, so the server gives them all in the same clock.
/// </para>
/// </remarks>
public readonly struct GameDateTime : IEquatable<GameDateTime>, IComparable<GameDateTime>
{
    /// <summary>The seconds in one step of the time of day.</summary>
    public const int SecondsPerStep = 4;

    // 21,600 steps in a day, so a time of day never sets every bit of its half.
    private const int StepsPerDay = 24 * 60 * 60 / SecondsPerStep;

    private const uint NeverPacked = uint.MaxValue;

    private static readonly DateTime FirstDay = new(1900, 1, 1, 0, 0, 0, DateTimeKind.Unspecified);

    /// <summary>A time from its packed value, as it is on the wire.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The time of day is past the end of its day, and the value is not <see cref="Never"/>.</exception>
    public GameDateTime(uint packed)
    {
        if (!IsValid(packed))
        {
            throw new ArgumentOutOfRangeException(nameof(packed), packed, "The time of day is past the end of its day.");
        }

        Packed = packed;
    }

    private GameDateTime(int day, int step)
    {
        Packed = ((uint)step << 16) | (uint)day;
    }

    /// <summary>The time that never comes: later than every other.</summary>
    public static GameDateTime Never => new(NeverPacked);

    /// <summary>The value as the wire carries it.</summary>
    public uint Packed { get; }

    /// <summary>The day, counted from 1 January 1900, which is day 0.</summary>
    public ushort Day => (ushort)Packed;

    /// <summary>The time of day, in steps of <see cref="SecondsPerStep"/> seconds from midnight.</summary>
    public ushort Step => (ushort)(Packed >> 16);

    /// <summary>Whether this is <see cref="Never"/>.</summary>
    public bool IsNever => Packed == NeverPacked;

    /// <summary>Whether <paramref name="left"/> and <paramref name="right"/> are the same time.</summary>
    public static bool operator ==(GameDateTime left, GameDateTime right) => left.Equals(right);

    /// <summary>Whether <paramref name="left"/> and <paramref name="right"/> are different times.</summary>
    public static bool operator !=(GameDateTime left, GameDateTime right) => !left.Equals(right);

    /// <summary>Whether <paramref name="left"/> comes before <paramref name="right"/>.</summary>
    public static bool operator <(GameDateTime left, GameDateTime right) => left.CompareTo(right) < 0;

    /// <summary>Whether <paramref name="left"/> comes before <paramref name="right"/> or is the same time.</summary>
    public static bool operator <=(GameDateTime left, GameDateTime right) => left.CompareTo(right) <= 0;

    /// <summary>Whether <paramref name="left"/> comes after <paramref name="right"/>.</summary>
    public static bool operator >(GameDateTime left, GameDateTime right) => left.CompareTo(right) > 0;

    /// <summary>Whether <paramref name="left"/> comes after <paramref name="right"/> or is the same time.</summary>
    public static bool operator >=(GameDateTime left, GameDateTime right) => left.CompareTo(right) >= 0;

    /// <summary>
    /// The time <paramref name="value"/> shows, to the step below it. Its
    /// <see cref="DateTime.Kind"/> is not looked at: give it in the clock the client is to see.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The day is before 1 January 1900 or after the last day 16 bits can count.</exception>
    public static GameDateTime FromDateTime(DateTime value)
    {
        var day = (value.Date - FirstDay).Days;
        if (day is < 0 or > ushort.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(value), value, "The client cannot hold a day this far from 1 January 1900.");
        }

        return new GameDateTime(day, (int)(value.TimeOfDay.Ticks / (TimeSpan.TicksPerSecond * SecondsPerStep)));
    }

    /// <summary>The time this shows, with no time zone.</summary>
    /// <exception cref="InvalidOperationException">This is <see cref="Never"/>, which no <see cref="DateTime"/> can show.</exception>
    public DateTime ToDateTime() =>
        IsNever
            ? throw new InvalidOperationException("Never is no time a DateTime can show.")
            : FirstDay.AddDays(Day).AddSeconds(Step * SecondsPerStep);

    /// <summary>Orders this before, with or after <paramref name="other"/>: by day, then by time of day, as the client does.</summary>
    public int CompareTo(GameDateTime other)
    {
        var byDay = Day.CompareTo(other.Day);
        return byDay != 0 ? byDay : Step.CompareTo(other.Step);
    }

    /// <summary>Whether <paramref name="other"/> is the same time.</summary>
    public bool Equals(GameDateTime other) => Packed == other.Packed;

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is GameDateTime other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode() => Packed.GetHashCode();

    /// <summary>The time as year, month, day and time of day, or "never".</summary>
    public override string ToString() =>
        IsNever ? "never" : ToDateTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    internal static GameDateTime ReadFrom(ref PacketReader reader)
    {
        var packed = reader.ReadUInt32();
        if (!IsValid(packed))
        {
            reader.Fail(PacketError.UnexpectedValue);
            return default;
        }

        return new GameDateTime(packed);
    }

    internal void WriteTo(PacketWriter writer) => writer.WriteUInt32(Packed);

    private static bool IsValid(uint packed) => packed == NeverPacked || (packed >> 16) < StepsPerDay;
}
