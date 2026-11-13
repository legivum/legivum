using System.Diagnostics;
using System.Security.Cryptography;
using Legivum.Modules.Media.Features.Covers;
using Legivum.Modules.Media.Infrastructure;
using Microsoft.Extensions.Options;
using Xunit;

namespace Legivum.Media.UnitTests;

public sealed class CoverObjectStoreTests
{
    [Theory]
    [InlineData("directory")]
    [InlineData("symlink")]
    [InlineData("fifo")]
    [InlineData("unexpected-name")]
    public async Task InventoryRejectsUnexpectedEntriesWithoutPublishingOrDeletingThem(string kind)
    {
        if (!OperatingSystem.IsLinux()) return;
        string root = Path.Combine(Path.GetTempPath(), "legivum-cover-unsafe-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            Guid id = Guid.NewGuid();
            string path = Path.Combine(root, id.ToString("N") + ".jpg");
            if (kind == "directory") Directory.CreateDirectory(path);
            else if (kind == "symlink") File.CreateSymbolicLink(path, Path.Combine(root, "missing-target"));
            else if (kind == "fifo") CreateFifo(path);
            else await File.WriteAllBytesAsync(Path.Combine(root, "unexpected"), [1], TestContext.Current.CancellationToken);
            var store = new FileSystemCoverObjectStore(Options.Create(new CoverStorageOptions
            {
                RootPath = root,
                MaximumStoredBytes = 1024,
            }));
            Assert.Throws<IOException>(() => store.ReadOldFiles(DateTimeOffset.UtcNow, 100, 0));
            Guid newId = Guid.NewGuid();
            await Assert.ThrowsAsync<IOException>(() => store.WriteAsync(newId, new byte[] { 1 }, TestContext.Current.CancellationToken));
            Assert.False(File.Exists(Path.Combine(root, newId.ToString("N") + ".jpg")));
            if (kind != "unexpected-name") Assert.Throws<IOException>(() => store.Delete(id));
            Assert.Single(Directory.EnumerateFileSystemEntries(root));
            if (kind == "fifo")
            {
                await Assert.ThrowsAsync<IOException>(() => store.ReadAsync(id, 1,
                    Convert.ToHexStringLower(SHA256.HashData(new byte[] { 1 })), TestContext.Current.CancellationToken));
            }
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private static void CreateFifo(string path)
    {
        var start = new ProcessStartInfo("mkfifo") { UseShellExecute = false };
        start.ArgumentList.Add(path);
        using Process process = Process.Start(start) ?? throw new InvalidOperationException("FIFO fixture could not start.");
        if (!process.WaitForExit(5000))
        {
            process.Kill(entireProcessTree: true);
            throw new InvalidOperationException("FIFO fixture creation timed out.");
        }
        Assert.Equal(0, process.ExitCode);
    }

    [Fact]
    public void OrphanScanAdvancesPastFirstHundredOldOwnedFiles()
    {
        if (!OperatingSystem.IsLinux()) return;
        string root = Path.Combine(Path.GetTempPath(), "legivum-cover-page-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var ids = new HashSet<Guid>();
            for (int index = 0; index < 101; index++)
            {
                Guid id = Guid.NewGuid();
                ids.Add(id);
                string path = Path.Combine(root, id.ToString("N") + ".jpg");
                File.WriteAllBytes(path, [0xff]);
                File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-2));
            }
            var store = new FileSystemCoverObjectStore(Options.Create(new CoverStorageOptions { RootPath = root }));
            StoredCoverPage first = store.ReadOldFiles(DateTimeOffset.UtcNow.AddDays(-1), 100, 0);
            StoredCoverPage second = store.ReadOldFiles(DateTimeOffset.UtcNow.AddDays(-1), 100, first.NextOffset);
            Assert.Equal(100, first.Files.Count);
            Assert.Single(second.Files);
            Assert.Equal(0, second.NextOffset);
            Assert.True(ids.SetEquals(first.Files.Select(item => item.Id).Concat(second.Files.Select(item => item.Id))));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
