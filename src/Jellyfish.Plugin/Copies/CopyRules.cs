using System.Globalization;

namespace Jellyfish.Plugin;

/// <summary>When a copy of the databases is due, and which ones to keep. The name of a copy is its moment, in UTC.</summary>
internal static class CopyRules
{
    public const string Format = "yyyyMMdd-HHmmss";
    private const int Newest = 3;
    private const int Days = 7;
    private const int Weeks = 5;
    private static readonly TimeSpan Every = TimeSpan.FromHours(24);
    private static readonly TimeSpan EveryPartial = TimeSpan.FromHours(6);

    /// <summary>What follows the moment in the name of a copy that lacks a database: it is not one of the others, neither to count nor to delete.</summary>
    public const string Partial = "-parziale";

    /// <summary>Null for whatever is not a complete copy: it is never counted, nor deleted.</summary>
    public static DateTime? Moment(string name)
        => DateTime.TryParseExact(name, Format, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var moment) ? moment : null;

    public static DateTime? PartialMoment(string name) => name.EndsWith(Partial, StringComparison.Ordinal) ? Moment(name[..^Partial.Length]) : null;

    /// <summary>A copy made in the future means that the clock was wrong. It is as if it were not there: not counted, not the last one, not deleted.</summary>
    public static bool IsPast(DateTime copy, DateTime now) => copy - now <= TimeSpan.FromHours(1);

    /// <summary>One a day. After a partial one it is tried again earlier, but not at every look: it would fill the disk.</summary>
    public static bool IsDue(IEnumerable<DateTime> complete, IEnumerable<DateTime> partial, DateTime now)
        => !complete.Any(c => IsPast(c, now) && now - c < Every) && !partial.Any(c => IsPast(c, now) && now - c < EveryPartial);

    /// <summary>The older ones of those that lack something.</summary>
    public static IReadOnlyList<DateTime> ExpiredPartial(IEnumerable<DateTime> partial, DateTime now)
        => partial.Where(c => IsPast(c, now)).OrderDescending().Skip(Newest).ToList();

    /// <summary>
    /// What is left once these are kept: the last three, the last one of each of the last seven days that have one, and of each
    /// of the last five weeks. By what there is, not by the calendar: a server that was off for a month loses nothing.
    /// </summary>
    /// <param name="whole">The last copy with everything in it: never deleted, however many poorer ones come after.</param>
    public static IReadOnlyList<DateTime> Expired(IEnumerable<DateTime> copies, DateTime now, DateTime? whole = null)
    {
        var all = copies.Where(c => IsPast(c, now)).OrderDescending().ToList();
        var kept = all.Take(Newest)
            .Concat(all.DistinctBy(c => c.Date).Take(Days))
            .Concat(all.DistinctBy(c => c.Date.AddDays(-(((int)c.DayOfWeek + 6) % 7))).Take(Weeks))
            .ToHashSet();
        return all.Where(c => !kept.Contains(c) && c != whole).ToList();
    }
}
