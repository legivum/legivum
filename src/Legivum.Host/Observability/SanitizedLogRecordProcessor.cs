using OpenTelemetry;
using OpenTelemetry.Logs;

namespace Legivum.Host.Observability;

internal sealed class SanitizedLogRecordProcessor :
    BaseProcessor<LogRecord>
{
    public override void OnEnd(LogRecord data)
    {
        data.Exception = null;

        if (data.Attributes is null)
        {
            return;
        }

        var safeAttributes = data.Attributes
            .Where(attribute =>
                !TelemetryPrivacyPolicy.IsSensitiveAttribute(
                    attribute.Key))
            .ToArray();

        if (safeAttributes.Length != data.Attributes.Count)
        {
            data.Attributes = safeAttributes;
        }
    }
}
