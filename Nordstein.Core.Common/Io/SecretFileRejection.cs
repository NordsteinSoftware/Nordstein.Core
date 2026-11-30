namespace Nordstein.Core.Common.Io;

/// <summary>
/// Why <see cref="ISecretFileLoader"/> refused to load a file, ordered from the cheapest check to
/// the deepest.
/// </summary>
public enum SecretFileRejection
{
    /// <summary>The file passed every check; not a rejection.</summary>
    None = 0,

    /// <summary>
    /// No regular file exists at the path: it is missing, a directory, a FIFO, a socket or a device,
    /// or a directory on the way to it is missing or cannot be searched.
    /// </summary>
    Missing,

    /// <summary>
    /// The path is a symbolic link (also a dangling one); links are refused to prevent link-swap
    /// attacks. Links in the directories leading to the file are followed.
    /// </summary>
    IsSymlink,

    /// <summary>
    /// On Unix, the file is not mode <c>0600</c> or its parent directory is not mode <c>0700</c>
    /// (also when the directory cannot be searched, so the file cannot be opened).
    /// Not evaluated on Windows, where Unix permission bits do not apply.
    /// </summary>
    WrongMode,
}
