using Xunit;

namespace Legivum.Foundation.Tests.Observability;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class TelemetryExportTestGroup
{
    public const string Name = "Telemetry export";
}
