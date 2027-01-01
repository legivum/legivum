namespace Legivum.BuildingBlocks.Persistence;

/// <summary>
/// The time of something that was recorded elsewhere first, such as on a phone
/// without a server. A clock that runs ahead must not put it in the future.
/// </summary>
public static class OriginalTime
{
    public static DateTimeOffset Of(DateTimeOffset? given, DateTimeOffset now) =>
        given is DateTimeOffset time && time < now ? time.ToUniversalTime() : now;
}
