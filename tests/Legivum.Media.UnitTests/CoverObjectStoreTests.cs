using Legivum.Modules.Media.Features.Covers;
using Legivum.Modules.Media.Infrastructure;
using Microsoft.Extensions.Options;
using Xunit;

namespace Legivum.Media.UnitTests;

public sealed class CoverObjectStoreTests
{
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
