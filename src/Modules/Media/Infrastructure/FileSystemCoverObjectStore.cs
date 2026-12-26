using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Legivum.Modules.Media.Features.Covers;
using Microsoft.Extensions.Options;
using Microsoft.Win32.SafeHandles;

namespace Legivum.Modules.Media.Infrastructure;

// The server adapter uses Linux openat/O_NOFOLLOW and durable publication.
// Keys are generated UUIDs; input names and request paths never enter this API.
internal sealed partial class FileSystemCoverObjectStore(IOptions<CoverStorageOptions> options) : ICoverObjectStore
{
    private const int ReadOnly = 0;
    private const int WriteOnly = 1;
    private const int Create = 0x40;
    private const int Exclusive = 0x80;
    private const int NonBlocking = 0x800;
    private const int CloseOnExec = 0x80000;

    // Linux gives these two other numbers on ARM than on x86. There the x86
    // numbers mean O_DIRECT and O_LARGEFILE, and opening the folder fails.
    private static readonly bool IsArm =
        RuntimeInformation.ProcessArchitecture is Architecture.Arm64 or Architecture.Arm;
    private static readonly int DirectoryFlag = IsArm ? 0x4000 : 0x10000;
    private static readonly int NoFollow = IsArm ? 0x8000 : 0x20000;

    public async Task WriteAsync(Guid id, ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken)
    {
        if (bytes.Length is < 1 or > CoverImageProcessor.MaximumOutputBytes)
        {
            throw new IOException("The cover object size is invalid.");
        }
        using SafeFileHandle directory = OpenDirectory();
        CheckStorageBudget(directory, bytes.Length);
        using SafeFileHandle handle = OpenFile(directory, id, WriteOnly | Create | Exclusive, 0x1a0); // 0640
        await using var stream = new FileStream(handle, FileAccess.Write, 64 * 1024, isAsync: false);
        await stream.WriteAsync(bytes, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        stream.Flush(flushToDisk: true);
        FlushDirectory(directory);
    }

    public async Task<byte[]> ReadAsync(Guid id, int expectedBytes, string expectedSha256, CancellationToken cancellationToken)
    {
        if (expectedBytes is < 1 or > CoverImageProcessor.MaximumOutputBytes)
        {
            throw new IOException("The cover object metadata is invalid.");
        }
        using SafeFileHandle directory = OpenDirectory();
        using SafeFileHandle handle = OpenFile(directory, id, ReadOnly | NonBlocking);
        await using var stream = new FileStream(handle, FileAccess.Read, 64 * 1024, isAsync: false);
        if (stream.Length != expectedBytes)
        {
            throw new IOException("The cover object is unavailable.");
        }
        byte[] bytes = new byte[expectedBytes];
        await stream.ReadExactlyAsync(bytes, cancellationToken);
        if (!string.Equals(Convert.ToHexStringLower(SHA256.HashData(bytes)), expectedSha256, StringComparison.Ordinal))
        {
            throw new IOException("The cover object is unavailable.");
        }
        return bytes;
    }

    public void Delete(Guid id)
    {
        using SafeFileHandle directory = OpenDirectory();
        string name = Name(id);
        // Missing retired files are expected after a crash between unlink and
        // cleanup-intent completion. Unexpected entries must never be removed.
        if (AssertRegularFile(directory, name, 0x100, allowMissing: true) &&
            NativeUnlinkAt(directory, name, 0) != 0 && Marshal.GetLastPInvokeError() != 2)
        {
            throw new IOException("The cover object could not be removed.");
        }
        FlushDirectory(directory);
    }

    public StoredCoverPage ReadOldFiles(DateTimeOffset before, int limit, int offset)
    {
        if (limit is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(limit));
        if (offset is < 0 or > 100_000) throw new ArgumentOutOfRangeException(nameof(offset));
        using SafeFileHandle directory = OpenDirectory();
        var candidates = new List<StoredCoverFile>();
        int visited = 0;
        foreach (FileInfo file in EnumerateFiles(directory))
        {
            if (++visited > 100_000) throw new IOException("The cover storage inventory is too large.");
            if (visited <= offset) continue;
            if (file.LastWriteTimeUtc >= before.UtcDateTime) continue;
            candidates.Add(new StoredCoverFile(Guid.ParseExact(file.Name[..32], "N"), file.Length, file.LastWriteTimeUtc));
            if (candidates.Count == limit) return new StoredCoverPage(candidates, visited);
        }
        return new StoredCoverPage(candidates, 0);
    }

    private SafeFileHandle OpenDirectory()
    {
        if (!OperatingSystem.IsLinux())
        {
            throw new IOException("Cover filesystem storage requires Linux.");
        }
        string root = options.Value.RootPath;
        if (!Path.IsPathFullyQualified(root) || root != Path.GetFullPath(root) || options.Value.MaximumStoredBytes < 0)
        {
            throw new IOException("The cover storage configuration is invalid.");
        }
        DirectoryInfo? ancestor = new(root);
        while (ancestor is not null)
        {
            if (ancestor.LinkTarget is not null) throw new IOException("The cover storage directory is invalid.");
            ancestor = ancestor.Parent;
        }
        if (!Directory.Exists(root)) throw new IOException("The cover storage directory is unavailable.");
        int descriptor = NativeOpen(root, ReadOnly | DirectoryFlag | NoFollow | CloseOnExec);
        if (descriptor < 0) throw new IOException("The cover storage directory is unavailable.");
        return new SafeFileHandle((IntPtr)descriptor, ownsHandle: true);
    }

    private void CheckStorageBudget(SafeFileHandle directory, int additionalBytes)
    {
        long maximumBytes = options.Value.MaximumStoredBytes;
        if (maximumBytes == 0) return;
        long total = additionalBytes;
        int count = 0;
        foreach (FileInfo file in EnumerateFiles(directory))
        {
            if (++count > 100_000) throw new IOException("The cover storage inventory is too large.");
            total = checked(total + file.Length);
            if (total > maximumBytes) throw new IOException("The cover storage budget is exhausted.");
        }
        if (total > maximumBytes) throw new IOException("The cover storage budget is exhausted.");
    }

    private IEnumerable<FileInfo> EnumerateFiles(SafeFileHandle directory)
    {
        foreach (FileSystemInfo entry in new DirectoryInfo(options.Value.RootPath).EnumerateFileSystemInfos())
        {
            if (entry is not FileInfo file) throw new IOException("The cover storage inventory is invalid.");
            ValidateFile(file);
            AssertRegularFile(directory, file.Name, 0x100); // AT_SYMLINK_NOFOLLOW
            yield return file;
        }
    }

    private static void ValidateFile(FileInfo file)
    {
        if (file.LinkTarget is not null || file.Name.Length != 36 ||
            !file.Name.EndsWith(".jpg", StringComparison.Ordinal) ||
            !Guid.TryParseExact(file.Name[..32], "N", out Guid id) || id == Guid.Empty ||
            file.Name != Name(id) || file.Length is < 0 or > CoverImageProcessor.MaximumOutputBytes)
        {
            throw new IOException("The cover storage inventory is invalid.");
        }
    }

    private static string Name(Guid id) => id == Guid.Empty
        ? throw new ArgumentException("The cover object identity is invalid.", nameof(id))
        : id.ToString("N", CultureInfo.InvariantCulture) + ".jpg";

    private static SafeFileHandle OpenFile(SafeFileHandle directory, Guid id, int flags, int mode = 0)
    {
        int descriptor = NativeOpenAt(directory, Name(id), flags | NoFollow | CloseOnExec, mode);
        if (descriptor < 0) throw new IOException("The cover object is unavailable.");
        var handle = new SafeFileHandle((IntPtr)descriptor, ownsHandle: true);
        try
        {
            AssertRegularFile(handle, "", 0x1000); // AT_EMPTY_PATH validates the opened descriptor.
            return handle;
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    private static bool AssertRegularFile(SafeFileHandle directory, string name, int flags, bool allowMissing = false)
    {
        // statx has a stable Linux ABI across supported 64-bit architectures.
        // FileInfo alone treats FIFO/socket/device entries as zero-byte files.
        if (NativeStatx(directory, name, flags, 1, out FileStatus status) != 0)
        {
            if (allowMissing && Marshal.GetLastPInvokeError() == 2) return false;
            throw new IOException("The cover storage entry is unavailable.");
        }
        if ((status.Mask & 1) == 0 || (status.Mode & 0xf000) != 0x8000)
            throw new IOException("The cover storage entry is not a regular file.");
        return true;
    }

    [StructLayout(LayoutKind.Explicit, Size = 256)]
    private struct FileStatus
    {
        [FieldOffset(0)] public uint Mask;
        [FieldOffset(28)] public ushort Mode;
    }

    private static void FlushDirectory(SafeFileHandle directory)
    {
        if (NativeFsync(directory) != 0) throw new IOException("The cover storage could not be synchronized.");
    }

    [LibraryImport("libc", EntryPoint = "open", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int NativeOpen(string path, int flags);

    [LibraryImport("libc", EntryPoint = "openat", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int NativeOpenAt(SafeFileHandle directory, string name, int flags, int mode);

    [LibraryImport("libc", EntryPoint = "statx", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int NativeStatx(SafeFileHandle directory, string name, int flags, uint mask, out FileStatus status);

    [LibraryImport("libc", EntryPoint = "unlinkat", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int NativeUnlinkAt(SafeFileHandle directory, string name, int flags);

    [LibraryImport("libc", EntryPoint = "fsync", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static partial int NativeFsync(SafeFileHandle descriptor);
}
