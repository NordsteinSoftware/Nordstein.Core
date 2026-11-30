namespace Nordstein.Core.Common.Io.Internal;

/// <summary>
/// Mode-checked secret-file loader. See <see cref="ISecretFileLoader"/>.
/// </summary>
internal sealed class SecretFileLoader : ISecretFileLoader
{
    private const UnixFileMode FileMode0600 = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    private const UnixFileMode DirectoryMode0700 =
        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    public byte[] Load(string path)
    {
        if (!TryLoad(path, out byte[] bytes, out SecretFileRejection rejection))
        {
            throw new SecretFileException(rejection, path);
        }

        return bytes;
    }

    public bool TryLoad(string path, out byte[] bytes, out SecretFileRejection rejection)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);

        if (OperatingSystem.IsLinux())
        {
            // Every check on the open descriptor, and the read from it: no check-then-read gap.
            rejection = LinuxSecretFile.TryRead(path, out bytes);
            return rejection == SecretFileRejection.None;
        }

        return TryLoadByPath(path, out bytes, out rejection);
    }

    /// <summary>
    /// The path-based checks for Windows and non-Linux Unix: each check and the read look the path
    /// up again, so an entry swapped in between is read.
    /// </summary>
    private static bool TryLoadByPath(string path, out byte[] bytes, out SecretFileRejection rejection)
    {
        bytes = [];

        if (!File.Exists(path))
        {
            rejection = SecretFileRejection.Missing;
            return false;
        }

        if (new FileInfo(path).LinkTarget is not null)
        {
            rejection = SecretFileRejection.IsSymlink;
            return false;
        }

        if (!HasExpectedUnixModes(path))
        {
            rejection = SecretFileRejection.WrongMode;
            return false;
        }

        bytes = File.ReadAllBytes(path);
        rejection = SecretFileRejection.None;
        return true;
    }

    private static bool HasExpectedUnixModes(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            // Unix permission bits do not apply on Windows; existence and symlink checks still hold.
            return true;
        }

        if (File.GetUnixFileMode(path) != FileMode0600)
        {
            return false;
        }

        string? parent = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path));
        if (parent is not null && Directory.Exists(parent))
        {
            return File.GetUnixFileMode(parent) == DirectoryMode0700;
        }

        return true;
    }
}
