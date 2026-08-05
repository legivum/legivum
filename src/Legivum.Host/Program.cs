using Legivum.Host;
using Legivum.Host.Health;

if (HealthCheckCommand.IsRequested(args))
{
    return await HealthCheckCommand.RunAsync();
}

var app = HostApplication.Build(args);
await app.RunAsync();
return 0;

public partial class Program;
