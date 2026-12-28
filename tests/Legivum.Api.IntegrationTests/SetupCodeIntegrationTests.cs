using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Legivum.BuildingBlocks.Persistence;
using Legivum.Modules.IdentityAccess.Features.SetupCodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Legivum.Api.IntegrationTests;

// An installation from a home server's app store: no terminal, a code in a file.
public sealed class SetupCodeIntegrationTests(IdentityAccessWebApplicationFactory factory)
    : IClassFixture<IdentityAccessWebApplicationFactory>, IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("legivum-setup-code-").FullName;

    [Fact]
    [Trait("Category", "Integration")]
    public async Task CodeInTheFile_CreatesTheFirstAccountOnce()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        CancellationToken cancellationToken = timeout.Token;
        string path = Path.Combine(folder, "SETUP-CODE.txt");
        var file = new SetupCodeFile(path);
        await using WebApplicationFactory<Program> host = factory.WithWebHostBuilder(
            builder => builder.UseSetting(SetupCodeFile.ConfigurationKey, path));
        using HttpClient client = host.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
        });

        string first = await WaitForCodeAsync(file, cancellationToken);
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
        }

        using (JsonDocument status = await StatusAsync(client, cancellationToken))
        {
            Assert.True(status.RootElement.GetProperty("setupRequired").GetBoolean());
            Assert.True(status.RootElement.GetProperty("acceptsCode").GetBoolean());
        }

        // A code that still works stays, so nobody types one that just changed.
        await using (AsyncServiceScope scope = host.Services.CreateAsyncScope())
        {
            var issuer = new SetupCodeIssuer(
                scope.ServiceProvider.GetRequiredService<LegivumDbContext>(),
                TimeProvider.System);
            Assert.True(await issuer.RefreshAsync(file, cancellationToken));
            Assert.Equal(first, await file.ReadCodeAsync(cancellationToken));

            await factory.ExpireSetupCredentialAsync(cancellationToken);
        }

        using (HttpResponseMessage expired = await CompleteAsync(client, first, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.BadRequest, expired.StatusCode);
        }

        string second = first;
        await using (AsyncServiceScope scope = host.Services.CreateAsyncScope())
        {
            var issuer = new SetupCodeIssuer(
                scope.ServiceProvider.GetRequiredService<LegivumDbContext>(),
                TimeProvider.System);
            Assert.True(await issuer.RefreshAsync(file, cancellationToken));
            second = await WaitForCodeAsync(file, cancellationToken);
        }

        Assert.NotEqual(first, second);
        using (HttpResponseMessage wrong = await CompleteAsync(
            client,
            SetupCode.Create(),
            cancellationToken))
        {
            Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        }

        using (HttpResponseMessage completed = await CompleteAsync(
            client,
            second.Replace("-", " ", StringComparison.Ordinal),
            cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, completed.StatusCode);
        }

        using (HttpResponseMessage again = await CompleteAsync(client, second, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
        }

        using (JsonDocument status = await StatusAsync(client, cancellationToken))
        {
            Assert.False(status.RootElement.GetProperty("setupRequired").GetBoolean());
            Assert.False(status.RootElement.GetProperty("acceptsCode").GetBoolean());
        }

        while (File.Exists(path))
        {
            await Task.Delay(TimeSpan.FromMilliseconds(200), cancellationToken);
        }

        string logs = string.Join('\n', factory.CapturedLogs.Snapshot());
        Assert.DoesNotContain(first, logs, StringComparison.Ordinal);
        Assert.DoesNotContain(second, logs, StringComparison.Ordinal);
    }

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private static async Task<string> WaitForCodeAsync(
        SetupCodeFile file,
        CancellationToken cancellationToken)
    {
        string? code;
        while ((code = await file.ReadCodeAsync(cancellationToken)) is null)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(100), cancellationToken);
        }

        return code.Trim();
    }

    private static Task<HttpResponseMessage> CompleteAsync(
        HttpClient client,
        string code,
        CancellationToken cancellationToken) =>
        client.PostAsJsonAsync(
            "/api/v1/setup/complete",
            new
            {
                credential = $"v2.{code}",
                username = "HomeOwner",
                password = "correct horse battery staple 2026",
            },
            cancellationToken);

    private static async Task<JsonDocument> StatusAsync(
        HttpClient client,
        CancellationToken cancellationToken) =>
        Assert.IsType<JsonDocument>(await client.GetFromJsonAsync<JsonDocument>(
            "/api/v1/setup/status",
            cancellationToken));
}
