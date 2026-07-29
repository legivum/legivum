using System.Diagnostics;
using OpenTelemetry;

namespace Legivum.Host.Observability;

internal sealed class SanitizedServerActivityProcessor :
    BaseProcessor<Activity>
{
    public override void OnEnd(Activity data)
    {
        if (data.Kind != ActivityKind.Server)
        {
            return;
        }

        foreach (string attributeName in
            TelemetryPrivacyPolicy.SensitiveAttributeNames)
        {
            data.SetTag(attributeName, value: null);
        }

        List<string>? sensitiveHeaders = null;
        foreach (var tag in data.TagObjects)
        {
            if (TelemetryPrivacyPolicy.IsSensitiveAttribute(tag.Key))
            {
                (sensitiveHeaders ??= []).Add(tag.Key);
            }
        }

        if (sensitiveHeaders is not null)
        {
            foreach (string attributeName in sensitiveHeaders)
            {
                data.SetTag(attributeName, value: null);
            }
        }

        data.TraceStateString = null;
        NormalizeDisplayName(data);
    }

    private static void NormalizeDisplayName(Activity activity)
    {
        if (activity.GetTagItem("http.route") is not string route)
        {
            return;
        }

        string? method =
            activity.GetTagItem("http.request.method")?.ToString() ??
            activity.GetTagItem("http.method")?.ToString();
        activity.DisplayName = string.IsNullOrWhiteSpace(method)
            ? route
            : $"{method} {route}";
    }
}
