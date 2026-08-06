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
    [Fact]
    public void HostApplication_UsesStableApplicationNameForDataProtection()
    {
        using var directory = new TemporaryDirectory();
        using WebApplication app = Build(directory.Path);

        var options = app.Services
            .GetRequiredService<IOptions<DataProtectionOptions>>()
            .Value;

        Assert.Equal(
            LegivumDataProtectionExtensions.ApplicationName,
            options.ApplicationDiscriminator);
    }

    [Fact]
    public void HostApplication_PersistsKeysToTheConfiguredFileSystemPath()
    {
        using var directory = new TemporaryDirectory();
        using WebApplication app = Build(directory.Path);

        FileSystemXmlRepository repository = ResolveRepository(app);

        Assert.Equal(directory.Path, repository.Directory.FullName);
    }

    [Fact]
    public void HostApplication_DefaultsToTheFixedRuntimeKeyRingPath()
    {
        using WebApplication app = HostApplication.Build(
        [
            "--environment",
            "Production",
            "--ConnectionStrings:Database",
            "Host=127.0.0.1;Database=legivum",
        ]);

        FileSystemXmlRepository repository = ResolveRepository(app);

        Assert.Equal(
            LegivumDataProtectionExtensions.DefaultKeyRingPath,
            repository.Directory.FullName);
    }

    private static FileSystemXmlRepository ResolveRepository(WebApplication app)
    {
        var keyManagement = app.Services
            .GetRequiredService<IOptions<KeyManagementOptions>>()
            .Value;
        return Assert.IsType<FileSystemXmlRepository>(
            keyManagement.XmlRepository);
    }

    private static WebApplication Build(string keyRingPath) =>
        HostApplication.Build(
        [
            "--environment",
            "Production",
            "--ConnectionStrings:Database",
            "Host=127.0.0.1;Database=legivum",
            $"--{LegivumDataProtectionExtensions.KeyRingPathConfigurationKey}",
            keyRingPath,
        ]);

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
