using System.Globalization;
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
    private const string Usage =
        "Usage: Legivum.Management setup-link | reset-link <username> | list-accounts";

    internal static async Task<int> RunAsync(
        string[] args,
        CancellationToken cancellationToken)
    {
        if (args is not (["setup-link"] or ["reset-link", _] or ["list-accounts"]))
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
            return args switch
            {
                ["reset-link", string username] => await IssueResetLinkAsync(
                    scope.ServiceProvider,
                    origin,
                    username,
                    cancellationToken),
                ["list-accounts"] => await ListAccountsAsync(
                    scope.ServiceProvider,
                    cancellationToken),
                _ => await IssueSetupLinkAsync(
                    scope.ServiceProvider,
                    origin,
                    cancellationToken),
            };
        }
        catch (SetupLinkUnavailableException exception)
        {
            await Console.Error.WriteLineAsync(exception.Message);
            return FailureExitCode;
        }
        catch (PasswordResetUnavailableException exception)
        {
            await Console.Error.WriteLineAsync(exception.Message);
            return FailureExitCode;
        }
        catch (Exception)
        {
            // Generic on purpose: no connection string, origin or credential
            // detail is written to the console.
            await Console.Error.WriteLineAsync(args[0] switch
            {
                "reset-link" => "The reset link could not be created.",
                "list-accounts" => "The accounts could not be listed.",
                _ => "The setup link could not be created.",
            });
            return FailureExitCode;
        }
    }

    private static async Task<int> IssueSetupLinkAsync(
        IServiceProvider services,
        Uri origin,
        CancellationToken cancellationToken)
    {
        var issuer = services.GetRequiredService<ISetupLinkIssuer>();
        SetupLinkCredential credential = await issuer.IssueAsync(cancellationToken);
        await Console.Out.WriteLineAsync(CanonicalOrigin.CreateSetupLink(origin, credential));
        return 0;
    }

    private static async Task<int> IssueResetLinkAsync(
        IServiceProvider services,
        Uri origin,
        string username,
        CancellationToken cancellationToken)
    {
        var issuer = services.GetRequiredService<IPasswordResetLinkIssuer>();
        PasswordResetLinkCredential credential = await issuer.IssueAsync(
            username,
            cancellationToken);
        await Console.Out.WriteLineAsync(
            CanonicalOrigin.CreatePasswordResetLink(origin, credential));
        await Console.Error.WriteLineAsync(string.Create(
            CultureInfo.InvariantCulture,
            $"Single-use link for {ConsoleText.Escape(credential.Username)}; expires {credential.ExpiresAt:yyyy-MM-dd HH:mm} UTC."));
        return 0;
    }

    private static async Task<int> ListAccountsAsync(
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var listing = services.GetRequiredService<IAccountListing>();
        IReadOnlyList<AccountListingItem> accounts = await listing.ListAsync(cancellationToken);
        foreach (AccountListingItem account in accounts)
        {
            string role = account.IsInstanceAdmin ? "administrator" : "member";
            string status = account.IsActive ? "active" : "disabled";
            await Console.Out.WriteLineAsync(string.Create(
                CultureInfo.InvariantCulture,
                $"{ConsoleText.Escape(account.Username)}\t{role}\t{status}\tcreated {account.CreatedAt:yyyy-MM-dd}"));
        }
        return 0;
    }
}
