using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace Nordstein.Core.Common.Io.Internal;

/// <summary>
/// Reads a secret file on Linux with every custody check on open descriptors: the parent directory
/// is opened once (<c>O_PATH | O_DIRECTORY</c>), the entry is opened relative to it with
/// <c>openat(O_NOFOLLOW | O_NONBLOCK)</c>, both are checked with <c>statx(AT_EMPTY_PATH)</c>, and
/// the bytes are read from the same descriptor. Nothing is looked up by path after the open, so a
/// swap of the entry or the directory between check and read cannot change what is read.
/// </summary>
/// <remarks>
/// <c>statx</c> is used instead of <c>fstat</c> because its <c>struct statx</c> has one layout on
/// every Linux architecture, while <c>struct stat</c> differs between x86-64 and arm64. It needs
/// Linux 4.11, and glibc 2.28 or musl 1.2.5.
/// </remarks>
internal static partial class LinuxSecretFile
{
    private const int ORdOnly = 0;
    private const int ONoCtty = 0x100;
    private const int ONonBlock = 0x800;
    private const int OCloExec = 0x80000;
    private const int OPath = 0x200000;

    private const int Eperm = 1;
    private const int Enoent = 2;
    private const int Eintr = 4;
    private const int Enxio = 6;
    private const int Eacces = 13;
    private const int Enodev = 19;
    private const int Enotdir = 20;
    private const int Eloop = 40;

    private const int AtEmptyPath = 0x1000;
    private const int AtSymlinkNoFollow = 0x100;
    private const uint StatxType = 0x1;
    private const uint StatxMode = 0x2;
    private const uint StatxSize = 0x200;
    private const uint StatxWanted = StatxType | StatxMode | StatxSize;

    private const int TypeMask = 0xF000;
    private const int RegularFile = 0x8000;
    private const int PermissionMask = 0xFFF;
    private const int FileMode0600 = 0x180;
    private const int DirectoryMode0700 = 0x1C0;

    // O_NOFOLLOW and O_DIRECTORY are 0100000 and 040000 in asm-generic (Arm, Arm64, ppc64le, s390x,
    // riscv64, loongarch64); x86 and x86-64 are the exception at 0400000 and 0200000.
    private static readonly bool IsX86 =
        RuntimeInformation.ProcessArchitecture is Architecture.X86 or Architecture.X64;

    private static readonly int ONoFollow = IsX86 ? 0x20000 : 0x8000;
    private static readonly int ODirectory = IsX86 ? 0x10000 : 0x4000;

    /// <summary>
    /// Opens, checks and reads the secret file at <paramref name="path"/>.
    /// </summary>
    /// <returns>The failed check, or <see cref="SecretFileRejection.None"/> with the bytes.</returns>
    /// <exception cref="UnauthorizedAccessException">
    /// The file is mode <c>0600</c> in a <c>0700</c> directory but the process may not open it (another owner).
    /// </exception>
    /// <exception cref="IOException">A system call failed for another reason, or the file shrank while being read.</exception>
    [SupportedOSPlatform("linux")]
    internal static SecretFileRejection TryRead(string path, out byte[] bytes)
    {
        bytes = [];
        string name = Path.GetFileName(path);
        if (name.Length == 0)
        {
            return SecretFileRejection.Missing;
        }

        string? directory = Path.GetDirectoryName(path);
        int directoryDescriptor = Retry(() => Open(string.IsNullOrEmpty(directory) ? "." : directory, OPath | ODirectory | OCloExec), out int directoryErrno);
        if (directoryDescriptor < 0)
        {
            // A missing or unsearchable directory on the way: File.Exists answers false for these too.
            return directoryErrno is Enoent or Enotdir or Eacces or Eloop
                ? SecretFileRejection.Missing
                : throw Failure("open", directoryErrno, path);
        }

        try
        {
            return ReadEntry(directoryDescriptor, name, path, out bytes);
        }
        finally
        {
            // The directory descriptor was only read from; a failed close loses nothing.
            _ = Close(directoryDescriptor);
        }
    }

    /// <summary>
    /// Maps the errno of a failed <c>openat</c> of the entry to a rejection, or <c>null</c> when the
    /// errno needs a closer look (<c>EACCES</c>, <c>EPERM</c>) or is an IO error.
    /// </summary>
    internal static SecretFileRejection? RejectionForOpenError(int errno) => errno switch
    {
        Enoent => SecretFileRejection.Missing,
        Eloop => SecretFileRejection.IsSymlink,

        // A socket (ENXIO) or a device without a driver (ENXIO, ENODEV): not a regular file.
        Enxio or Enodev => SecretFileRejection.Missing,
        _ => null,
    };

    /// <summary>
    /// The custody checks on the facts of the open entry and its directory, in rejection order.
    /// </summary>
    internal static SecretFileRejection Check(int fileMode, int directoryMode)
    {
        if ((fileMode & TypeMask) != RegularFile)
        {
            return SecretFileRejection.Missing;
        }

        return (fileMode & PermissionMask) == FileMode0600 && (directoryMode & PermissionMask) == DirectoryMode0700
            ? SecretFileRejection.None
            : SecretFileRejection.WrongMode;
    }

    private static SecretFileRejection ReadEntry(int directoryDescriptor, string name, string path, out byte[] bytes)
    {
        bytes = [];
        int descriptor = Retry(() => OpenAt(directoryDescriptor, name, ORdOnly | ONoFollow | ONonBlock | ONoCtty | OCloExec), out int errno);
        if (descriptor < 0)
        {
            return RejectionForOpenError(errno) ?? Diagnose(directoryDescriptor, name, path, errno);
        }

        using SafeFileHandle handle = new(descriptor, ownsHandle: true);
        StatxBuffer file = Stat(descriptor, string.Empty, AtEmptyPath, path);
        StatxBuffer directory = Stat(directoryDescriptor, string.Empty, AtEmptyPath, path);
        SecretFileRejection rejection = Check(file.Mode, directory.Mode);
        if (rejection == SecretFileRejection.None)
        {
            bytes = Read(handle, file.Size, path);
        }

        return rejection;
    }

    /// <summary>
    /// Names the failed check when the entry could not be opened for lack of permission. The
    /// lookup by name only picks the rejection; nothing is read after it.
    /// </summary>
    private static SecretFileRejection Diagnose(int directoryDescriptor, string name, string path, int errno)
    {
        if (errno is not (Eacces or Eperm))
        {
            throw Failure("openat", errno, path);
        }

        StatxBuffer directory = Stat(directoryDescriptor, string.Empty, AtEmptyPath, path);
        if ((directory.Mode & PermissionMask) != DirectoryMode0700)
        {
            return SecretFileRejection.WrongMode;
        }

        StatxBuffer file = Stat(directoryDescriptor, name, AtSymlinkNoFollow, path);
        SecretFileRejection rejection = Check(file.Mode, directory.Mode);
        return rejection != SecretFileRejection.None
            ? rejection
            : throw new UnauthorizedAccessException($"Access to the secret file '{path}' is denied.");
    }

    private static byte[] Read(SafeFileHandle handle, ulong size, string path)
    {
        if (size > (ulong)Array.MaxLength)
        {
            throw new IOException($"The secret file '{path}' is too large to load.");
        }

        byte[] buffer = new byte[(int)size];
        int total = 0;
        while (total < buffer.Length)
        {
            int read = RandomAccess.Read(handle, buffer.AsSpan(total), total);
            if (read == 0)
            {
                throw new IOException($"The secret file '{path}' shrank while being read.");
            }

            total += read;
        }

        return buffer;
    }

    private static StatxBuffer Stat(int descriptor, string name, int flags, string path)
    {
        int result;
        StatxBuffer buffer;
        do
        {
            result = Statx(descriptor, name, flags, StatxWanted, out buffer);
        }
        while (result != 0 && Marshal.GetLastPInvokeError() == Eintr);

        if (result != 0)
        {
            throw Failure("statx", Marshal.GetLastPInvokeError(), path);
        }

        return (buffer.Mask & StatxWanted) == StatxWanted
            ? buffer
            : throw new IOException($"Could not check the secret file '{path}': statx returned no type, mode or size.");
    }

    private static int Retry(Func<int> call, out int errno)
    {
        int result;
        do
        {
            result = call();
            errno = result < 0 ? Marshal.GetLastPInvokeError() : 0;
        }
        while (result < 0 && errno == Eintr);

        return result;
    }

    private static IOException Failure(string call, int errno, string path)
        => new($"Could not load the secret file '{path}': {call} failed with errno {errno} ({Marshal.GetPInvokeErrorMessage(errno)}).");

    [LibraryImport("libc", EntryPoint = "open", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int Open(string path, int flags);

    [LibraryImport("libc", EntryPoint = "openat", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int OpenAt(int directoryDescriptor, string name, int flags);

    [LibraryImport("libc", EntryPoint = "statx", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int Statx(int directoryDescriptor, string name, int flags, uint mask, out StatxBuffer buffer);

    [LibraryImport("libc", EntryPoint = "close", SetLastError = true)]
    private static partial int Close(int descriptor);

    /// <summary>
    /// The fields of <c>struct statx</c> (256 bytes, the same layout on every architecture) that the checks read.
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 256)]
    private struct StatxBuffer
    {
        [FieldOffset(0)]
        public uint Mask;

        [FieldOffset(28)]
        public ushort Mode;

        [FieldOffset(40)]
        public ulong Size;
    }
}
