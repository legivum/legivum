using Legivum.Host;
using Legivum.Host.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace Legivum.Foundation.Tests.Hosting;

public sealed class DataProtectionTests
{
    // The configuration key a hostile operator would try to redirect the key
    // ring with. Production no longer reads it; the negative tests below prove
    // that supplying it through the command line or the environment is ignored.
    private const string HostileKeyRingPathConfigurationKey =
        "Legivum:DataProtection:KeyRingPath";

    private static readonly string[] ProductionArgs =
    [
        "--environment",
        "Production",
        "--ConnectionStrings:Database",
        "Host=127.0.0.1;Database=legivum",
    ];

    [Fact]
    public void HostApplication_UsesStableApplicationNameForDataProtection()
    {
        using WebApplication app = HostApplication.Build(ProductionArgs);

        var options = app.Services
            .GetRequiredService<IOptions<DataProtectionOptions>>()
            .Value;

        Assert.Equal(
            LegivumDataProtectionExtensions.ApplicationName,
            options.ApplicationDiscriminator);
    }

    [Fact]
    public void HostApplication_PersistsKeysToTheFixedRuntimePath()
    {
        using WebApplication app = HostApplication.Build(ProductionArgs);

        FileSystemXmlRepository repository = ResolveRepository(app);

        Assert.Equal(
            LegivumDataProtectionExtensions.KeyRingPath,
            repository.Directory.FullName);
    }

    [Fact]
    public void HostApplication_LetsTestsRedirectKeysThroughTheCompositionSeam()
    {
        using var directory = new TemporaryDirectory();
        using WebApplication app = HostApplication.Build(
            ProductionArgs,
            configureForTests: builder => builder.Services
                .AddDataProtection()
                .PersistKeysToFileSystem(new DirectoryInfo(directory.Path)));

        FileSystemXmlRepository repository = ResolveRepository(app);

        Assert.Equal(directory.Path, repository.Directory.FullName);
    }

    [Fact]
    public void HostApplication_IgnoresHostileKeyRingPathFromCommandLine()
    {
        using var directory = new TemporaryDirectory();
        using WebApplication app = HostApplication.Build(
        [
            "--environment",
            "Production",
            "--ConnectionStrings:Database",
            "Host=127.0.0.1;Database=legivum",
            $"--{HostileKeyRingPathConfigurationKey}",
            directory.Path,
        ]);

        FileSystemXmlRepository repository = ResolveRepository(app);

        // Production must keep the fixed mounted-volume path even when a
        // command-line argument tries to redirect it elsewhere.
        Assert.Equal(
            LegivumDataProtectionExtensions.KeyRingPath,
            repository.Directory.FullName);
        Assert.NotEqual(directory.Path, repository.Directory.FullName);
    }

    [Fact]
    public void HostApplication_IgnoresHostileKeyRingPathFromEnvironment()
    {
        using var directory = new TemporaryDirectory();
        const string environmentKey =
            "Legivum__DataProtection__KeyRingPath";
        string? previous =
            Environment.GetEnvironmentVariable(environmentKey);
        Environment.SetEnvironmentVariable(environmentKey, directory.Path);
        try
        {
            using WebApplication app = HostApplication.Build(ProductionArgs);

            FileSystemXmlRepository repository = ResolveRepository(app);

            // An environment variable is the most likely production redirection
            // vector; it must not move the key ring off the mounted volume.
            Assert.Equal(
                LegivumDataProtectionExtensions.KeyRingPath,
                repository.Directory.FullName);
            Assert.NotEqual(directory.Path, repository.Directory.FullName);
        }
        finally
        {
            Environment.SetEnvironmentVariable(environmentKey, previous);
        }
    }

    private static FileSystemXmlRepository ResolveRepository(WebApplication app)
    {
        var keyManagement = app.Services
            .GetRequiredService<IOptions<KeyManagementOptions>>()
            .Value;
        return Assert.IsType<FileSystemXmlRepository>(
            keyManagement.XmlRepository);
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public TemporaryDirectory()
        {
            Path = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                $"legivum-dp-{Guid.NewGuid():N}");
            System.IO.Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            try
            {
                System.IO.Directory.Delete(Path, recursive: true);
            }
            catch (DirectoryNotFoundException)
            {
            }
        }
    }
}
