namespace Legivum.BuildingBlocks.Security;

// Metadata of an endpoint of the ordinary API that an access key may call, with
// every permission it takes. An endpoint without it refuses all keys, so
// forgetting it closes an endpoint instead of opening it. What the answer shows
// must be covered by the permissions: an endpoint whose answer carries a note or
// a place is not for this.
public sealed class AccessKeyOpening
{
    public AccessKeyOpening(params string[] permissions)
    {
        ArgumentNullException.ThrowIfNull(permissions);
        if (permissions.Length == 0)
        {
            throw new ArgumentException("An endpoint opens to keys with permissions only.", nameof(permissions));
        }
        Permissions = [.. permissions];
    }

    public IReadOnlyList<string> Permissions { get; }
}
