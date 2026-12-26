using System.Collections.Concurrent;

namespace Legivum.Modules.Assistants.Features;

// How often one credential may change something. It keeps the times of the last
// day, at most one hundred of them, so it can say exactly when there is room
// again. Counting starts over when the server does.
internal sealed class ChangeAllowance(TimeProvider timeProvider)
{
    // Enough to put a list in order in one conversation, far too little to
    // rework it without anyone noticing.
    internal const int PerMinute = 20;
    internal const int PerDay = 100;
    private const int TidyAbove = 1_000;
    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan Day = TimeSpan.FromDays(1);

    private readonly ConcurrentDictionary<Guid, List<DateTimeOffset>> uses = new();

    // Null when there is room, and the change is counted.
    internal ChangeRefusal? Take(Guid credentialId)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        if (uses.Count > TidyAbove)
        {
            Tidy(now);
        }

        while (true)
        {
            List<DateTimeOffset> times = uses.GetOrAdd(credentialId, static _ => []);
            lock (times)
            {
                if (!uses.TryGetValue(credentialId, out List<DateTimeOffset>? current) || current != times)
                {
                    // Tidied away in between.
                    continue;
                }
                times.RemoveAll(time => now - time >= Day);
                if (times.Count >= PerDay)
                {
                    return new ChangeRefusal(IsDaily: true, PerDay, SecondsUntil(times[^PerDay] + Day, now));
                }
                if (times.Count >= PerMinute && now - times[^PerMinute] < Minute)
                {
                    return new ChangeRefusal(
                        IsDaily: false,
                        PerMinute,
                        SecondsUntil(times[^PerMinute] + Minute, now));
                }
                times.Add(now);
                return null;
            }
        }
    }

    private void Tidy(DateTimeOffset now)
    {
        foreach ((Guid credentialId, List<DateTimeOffset> times) in uses)
        {
            lock (times)
            {
                if (times.Count == 0 || now - times[^1] >= Day)
                {
                    uses.TryRemove(new KeyValuePair<Guid, List<DateTimeOffset>>(credentialId, times));
                }
            }
        }
    }

    private static int SecondsUntil(DateTimeOffset then, DateTimeOffset now) =>
        Math.Max(1, (int)Math.Ceiling((then - now).TotalSeconds));
}

internal sealed record ChangeRefusal(bool IsDaily, int Limit, int RetryAfterSeconds);
