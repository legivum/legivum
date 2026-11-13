namespace Legivum.Modules.Media.Infrastructure;

internal sealed class CoverStorageOptions
{
    public string RootPath { get; set; } = "/var/lib/legivum/media/covers";
    public long MaximumStoredBytes { get; set; }
    public bool CleanupEnabled { get; set; } = true;
}
