using System.Globalization;
using Legivum.Modules.Libraries;
using Legivum.Modules.Libraries.Contracts;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace Legivum.Libraries.UnitTests;

public sealed class LibrarySyncPolicyTests
{
    [Fact]
    public void DefaultPolicy_UsesThirtyDayAccessAndCursorWithThirtyFiveDayRetention()
    {
        using ServiceProvider services = CreateServices(null);
        services.GetRequiredService<IStartupValidator>().Validate();
        Assert.Equal(new LibrarySyncPolicy(30, 30, 35), services.GetRequiredService<LibrarySyncPolicy>());
    }

    [Theory]
    [InlineData(90, 90, 100)]
    [InlineData(7, 7, 7)]
    [InlineData(60, 30, 35)]
    public void ConfiguredPolicy_UsesSelfHostedPeriods(int lease, int cursor, int retention)
    {
        using ServiceProvider services = CreateServices(Configuration(lease, cursor, retention));
        services.GetRequiredService<IStartupValidator>().Validate();
        Assert.Equal(new LibrarySyncPolicy(lease, cursor, retention), services.GetRequiredService<LibrarySyncPolicy>());
    }

    [Theory]
    [InlineData(0, 30, 35)]
    [InlineData(30, 0, 35)]
    [InlineData(-1, 30, 35)]
    [InlineData(30, 36, 35)]
    [InlineData(30, 30, int.MaxValue)]
    [InlineData(int.MaxValue, 30, 35)]
    public void InvalidPolicy_FailsStartupValidation(int lease, int cursor, int retention)
    {
        using ServiceProvider services = CreateServices(Configuration(lease, cursor, retention));
        Assert.Throws<OptionsValidationException>(() => services.GetRequiredService<IStartupValidator>().Validate());
    }

    private static IConfiguration Configuration(int lease, int cursor, int retention) =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["LibrarySync:AccessLeaseDays"] = lease.ToString(CultureInfo.InvariantCulture),
            ["LibrarySync:CursorLifetimeDays"] = cursor.ToString(CultureInfo.InvariantCulture),
            ["LibrarySync:RemovedRetentionDays"] = retention.ToString(CultureInfo.InvariantCulture),
        }).Build();

    private static ServiceProvider CreateServices(IConfiguration? configuration)
    {
        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(new TestClock());
        services.AddLibrariesModule(configuration);
        return services.BuildServiceProvider();
    }

    private sealed class TestClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 11, 14, 0, 0, 0, TimeSpan.Zero);
    }
}
