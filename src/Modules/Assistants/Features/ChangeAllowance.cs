using System.Collections.Concurrent;

namespace Legivum.Modules.Assistants.Features;

// How often one kind of change may happen. Each kind is counted apart, so that
// sorting a library leaves the room of the list of books to read as it is.
internal sealed record ChangeKind(string Name, int PerMinute, int PerDay)
{
    // Enough to put a list in order in one conversation, far too little to
    // rework it without anyone noticing.
    internal static readonly ChangeKind ReadingList = new("reading-list", 20, 100);

    // Counts whole plans, each of which a person agreed to: enough to sort a
    // large library in small portions.
    internal static readonly ChangeKind CategoryPlans = new("category-plans", 10, 40);

    // Readings, progress and ratings: a past year can be written down in one
    // evening, book by book.
    internal static readonly ChangeKind Readings = new("readings", 30, 300);

    // A bookmark that is opened and closed all day stays far below.
    internal static readonly ChangeKind Timer = new("timer", 10, 200);

    internal static readonly ChangeKind Notes = new("notes", 20, 200);
    internal static readonly ChangeKind Goal = new("goal", 5, 20);

    // Seen by everyone in the library, so fewer at a time.
    internal static readonly ChangeKind Books = new("books", 20, 200);
}

// How often one credential may change something. It keeps the times of the last
// day, at most as many as the day allows, so it can say exactly when there is
// room again. Counting starts over when the server does.
internal sealed class ChangeAllowance(TimeProvider timeProvider)
{
    private const int TidyAbove = 1_000;
    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan Day = TimeSpan.FromDays(1);

    private readonly ConcurrentDictionary<(Guid CredentialId, ChangeKind Kind), List<DateTimeOffset>> uses = new();

    // Null when there is room, and the change is counted.
    internal ChangeRefusal? Take(Guid credentialId, ChangeKind kind)
    {
        ArgumentNullException.ThrowIfNull(kind);
        (Guid, ChangeKind) key = (credentialId, kind);
        DateTimeOffset now = timeProvider.GetUtcNow();
        if (uses.Count > TidyAbove)
        {
            Tidy(now);
        }

        while (true)
        {
            List<DateTimeOffset> times = uses.GetOrAdd(key, static _ => []);
            lock (times)
            {
                if (!uses.TryGetValue(key, out List<DateTimeOffset>? current) || current != times)
                {
                    // Tidied away in between.
                    continue;
                }
                times.RemoveAll(time => now - time >= Day);
                if (times.Count >= kind.PerDay)
                {
                    return new ChangeRefusal(IsDaily: true, kind.PerDay, SecondsUntil(times[^kind.PerDay] + Day, now));
                }
                if (times.Count >= kind.PerMinute && now - times[^kind.PerMinute] < Minute)
                {
                    return new ChangeRefusal(
                        IsDaily: false,
                        kind.PerMinute,
                        SecondsUntil(times[^kind.PerMinute] + Minute, now));
                }
                times.Add(now);
                return null;
            }
        }
    }

    private void Tidy(DateTimeOffset now)
    {
        foreach (((Guid, ChangeKind) key, List<DateTimeOffset> times) in uses)
        {
            lock (times)
            {
                if (times.Count == 0 || now - times[^1] >= Day)
                {
                    uses.TryRemove(new KeyValuePair<(Guid, ChangeKind), List<DateTimeOffset>>(key, times));
                }
            }
        }
    }

    private static int SecondsUntil(DateTimeOffset then, DateTimeOffset now) =>
        Math.Max(1, (int)Math.Ceiling((then - now).TotalSeconds));
}

internal sealed record ChangeRefusal(bool IsDaily, int Limit, int RetryAfterSeconds);
