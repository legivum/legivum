using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.IdentityAccess;
using Legivum.Modules.IdentityAccess.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Legivum.Management;

internal static class ManagementApplication
{
    private const int FailureExitCode = 1;
    private const int UsageExitCode = 64;
    private const string Usage = "Usage: Legivum.Management setup-link";

    internal static async Task<int> RunAsync(
        string[] args,
        CancellationToken cancellationToken)
    {
        if (args is not ["setup-link"])
        {
            await Console.Error.WriteLineAsync(Usage);
            return UsageExitCode;
        }

        try
        {
            var builder = Host.CreateApplicationBuilder([]);
            builder.Logging.ClearProviders();
            Uri origin = CanonicalOrigin.Resolve(builder.Configuration);
            builder.Services.AddLegivumPersistence(builder.Configuration);
            builder.Services.AddIdentityAccessModule();

            await using ServiceProvider services = builder.Services.BuildServiceProvider();
            await using AsyncServiceScope scope = services.CreateAsyncScope();
            var issuer = scope.ServiceProvider.GetRequiredService<ISetupLinkIssuer>();
            SetupLinkCredential credential = await issuer.IssueAsync(cancellationToken);
            string setupLink = CanonicalOrigin.CreateSetupLink(origin, credential);
            await Console.Out.WriteLineAsync(setupLink);
            return 0;
        }
        catch (SetupLinkUnavailableException exception)
        {
            await Console.Error.WriteLineAsync(exception.Message);
            return FailureExitCode;
        }
        catch (Exception)
        {
            await Console.Error.WriteLineAsync("The setup link could not be created.");
            return FailureExitCode;
        }
    }
}
