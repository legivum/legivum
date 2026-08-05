using System.Text;
using Legivum.BuildingBlocks.Persistence;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Legivum.Foundation.Tests.Persistence;

public sealed class DatabaseConnectionStringResolverTests : IDisposable
{
    private const string MissingMessage =
        "The Database connection string is required.";
    private const string ConflictMessage =
        "Configure exactly one of ConnectionStrings:Database or "
            + "ConnectionStrings:Database_FILE.";
    private const string FileInvalidMessage =
        "The Database connection string file is invalid or unreadable.";
    private const string Secret =
        "Host=db.internal;Database=legivum;Username=app;Password=sup3r-secret";

    private readonly List<string> _temporaryPaths = [];

    [Fact]
    public void Resolve_WhenDirectValueIsPresent_ReturnsItVerbatim()
    {
        var configuration = Build(
            new()
            {
                ["ConnectionStrings:Database"] = Secret,
            });

        Assert.Equal(
            Secret,
            DatabaseConnectionStringResolver.Resolve(configuration));
    }

    [Fact]
    public void Resolve_WhenFileValueIsPresent_ReadsAndTrimsSingleTerminalNewline()
    {
        foreach (var terminator in new[] { "", "\n", "\r\n" })
        {
            var path = WriteSecretFile(
                Encoding.UTF8.GetBytes($"{Secret}{terminator}"));
            var configuration = Build(
                new()
                {
                    ["ConnectionStrings:Database_FILE"] = path,
                });

            Assert.Equal(
                Secret,
                DatabaseConnectionStringResolver.Resolve(configuration));
        }
    }

    [Fact]
    public void Resolve_WhenFileHasByteOrderMark_AcceptsStrictUtf8()
    {
        var bytes = new byte[] { 0xEF, 0xBB, 0xBF }
            .Concat(Encoding.UTF8.GetBytes(Secret))
            .ToArray();
        var configuration = Build(
            new()
            {
                ["ConnectionStrings:Database_FILE"] = WriteSecretFile(bytes),
            });

        Assert.Equal(
            Secret,
            DatabaseConnectionStringResolver.Resolve(configuration));
    }

    [Fact]
    public void Resolve_WhenBothSourcesAreProvided_FailsWithoutSecret()
    {
        var path = WriteSecretFile(Encoding.UTF8.GetBytes(Secret));
        var configuration = Build(
            new()
            {
                ["ConnectionStrings:Database"] = Secret,
                ["ConnectionStrings:Database_FILE"] = path,
            });

        var error = Assert.Throws<InvalidOperationException>(
            () => DatabaseConnectionStringResolver.Resolve(configuration));
        Assert.Equal(ConflictMessage, error.Message);
        AssertNoSecretLeak(error, path);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", "")]
    [InlineData("   ", null)]
    public void Resolve_WhenNoSourceIsProvided_RequiresConnectionString(
        string? direct,
        string? file)
    {
        var configuration = Build(
            new()
            {
                ["ConnectionStrings:Database"] = direct,
                ["ConnectionStrings:Database_FILE"] = file,
            });

        var error = Assert.Throws<InvalidOperationException>(
            () => DatabaseConnectionStringResolver.Resolve(configuration));
        Assert.Equal(MissingMessage, error.Message);
    }

    [Fact]
    public void Resolve_WhenFilePathIsRelative_FailsWithoutPath()
    {
        var configuration = Build(
            new()
            {
                ["ConnectionStrings:Database_FILE"] =
                    Path.Combine("relative", "secret"),
            });

        var error = Assert.Throws<InvalidOperationException>(
            () => DatabaseConnectionStringResolver.Resolve(configuration));
        Assert.Equal(FileInvalidMessage, error.Message);
    }

    [Fact]
    public void Resolve_WhenFileIsMissing_FailsWithoutPath()
    {
        var path = Path.Combine(
            Path.GetTempPath(),
            $"legivum-missing-{Guid.NewGuid():N}");
        var configuration = Build(
            new()
            {
                ["ConnectionStrings:Database_FILE"] = path,
            });

        var error = Assert.Throws<InvalidOperationException>(
            () => DatabaseConnectionStringResolver.Resolve(configuration));
        Assert.Equal(FileInvalidMessage, error.Message);
        AssertNoSecretLeak(error, path);
    }

    [Theory]
    [InlineData("")]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void Resolve_WhenFileIsEmpty_FailsWithoutPath(string content)
    {
        var configuration = Build(
            new()
            {
                ["ConnectionStrings:Database_FILE"] =
                    WriteSecretFile(Encoding.UTF8.GetBytes(content)),
            });

        var error = Assert.Throws<InvalidOperationException>(
            () => DatabaseConnectionStringResolver.Resolve(configuration));
        Assert.Equal(FileInvalidMessage, error.Message);
    }

    [Theory]
    [InlineData("   ")]
    [InlineData("\t")]
    [InlineData(" \t ")]
    [InlineData("  \n")]
    public void Resolve_WhenFileIsWhitespaceOnly_FailsWithoutPath(
        string content)
    {
        // A file whose only content is whitespace (after stripping a single
        // terminal newline) carries no connection string and is rejected. The
        // value is not trimmed; it is inspected for a non-whitespace character.
        var configuration = Build(
            new()
            {
                ["ConnectionStrings:Database_FILE"] =
                    WriteSecretFile(Encoding.UTF8.GetBytes(content)),
            });

        var error = Assert.Throws<InvalidOperationException>(
            () => DatabaseConnectionStringResolver.Resolve(configuration));
        Assert.Equal(FileInvalidMessage, error.Message);
    }

    [Fact]
    public void Resolve_WhenFileHasInteriorWhitespace_KeepsItVerbatim()
    {
        // The contract trims exactly one terminal newline and nothing else, so
        // interior and non-newline whitespace survive as-is.
        const string padded = "  Host=db;Database=legivum  ";
        var configuration = Build(
            new()
            {
                ["ConnectionStrings:Database_FILE"] =
                    WriteSecretFile(Encoding.UTF8.GetBytes($"{padded}\n")),
            });

        Assert.Equal(
            padded,
            DatabaseConnectionStringResolver.Resolve(configuration));
    }

    [Fact]
    public void Resolve_WhenFileHasEmbeddedNewline_FailsAsMultiline()
    {
        var configuration = Build(
            new()
            {
                ["ConnectionStrings:Database_FILE"] = WriteSecretFile(
                    Encoding.UTF8.GetBytes($"{Secret}\nextra=1\n")),
            });

        var error = Assert.Throws<InvalidOperationException>(
            () => DatabaseConnectionStringResolver.Resolve(configuration));
        Assert.Equal(FileInvalidMessage, error.Message);
    }

    [Fact]
    public void Resolve_WhenFileHasNulByte_FailsAsInvalid()
    {
        var configuration = Build(
            new()
            {
                ["ConnectionStrings:Database_FILE"] = WriteSecretFile(
                    [.. Encoding.UTF8.GetBytes(Secret), 0x00]),
            });

        var error = Assert.Throws<InvalidOperationException>(
            () => DatabaseConnectionStringResolver.Resolve(configuration));
        Assert.Equal(FileInvalidMessage, error.Message);
    }

    [Fact]
    public void Resolve_WhenFileIsInvalidUtf8_FailsAsInvalid()
    {
        var configuration = Build(
            new()
            {
                ["ConnectionStrings:Database_FILE"] =
                    WriteSecretFile([0xFF, 0xFE, 0x00]),
            });

        var error = Assert.Throws<InvalidOperationException>(
            () => DatabaseConnectionStringResolver.Resolve(configuration));
        Assert.Equal(FileInvalidMessage, error.Message);
    }

    [Fact]
    public void Resolve_WhenFileExceedsSixteenKibibytes_FailsAsInvalid()
    {
        var oversized = new string('a', (16 * 1024) + 1);
        var configuration = Build(
            new()
            {
                ["ConnectionStrings:Database_FILE"] =
                    WriteSecretFile(Encoding.UTF8.GetBytes(oversized)),
            });

        var error = Assert.Throws<InvalidOperationException>(
            () => DatabaseConnectionStringResolver.Resolve(configuration));
        Assert.Equal(FileInvalidMessage, error.Message);
    }

    private static IConfiguration Build(Dictionary<string, string?> values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values)
            .Build();

    private static void AssertNoSecretLeak(
        Exception error,
        string path)
    {
        Assert.DoesNotContain("Password", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(path, error.Message, StringComparison.Ordinal);
    }

    private string WriteSecretFile(byte[] content)
    {
        var path = Path.Combine(
            Path.GetTempPath(),
            $"legivum-secret-{Guid.NewGuid():N}");
        File.WriteAllBytes(path, content);
        _temporaryPaths.Add(path);
        return path;
    }

    public void Dispose()
    {
        foreach (var path in _temporaryPaths)
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }
}
