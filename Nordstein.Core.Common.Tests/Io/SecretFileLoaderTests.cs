using System.Diagnostics;
using System.Net.Sockets;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Nordstein.Core.Common.Io;
using Nordstein.Core.Common.Lifecycle;
using Nordstein.Core.Testing;

namespace Nordstein.Core.Common.Tests.Io;

[TestClass]
public sealed class SecretFileLoaderTests : BaseTest<Module>
{
    private const UnixFileMode Mode0600 = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    private const UnixFileMode Mode0700 =
        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    private ISecretFileLoader Loader => GetServices().GetRequiredService<ISecretFileLoader>();

    private ITempDirectory NewTempDirectory()
        => GetServices().GetRequiredService<ITempDirectory.Create>()(null, "secret-file-test");

    [TestMethod]
    public void Load_WithValidModeAndParent_ReturnsBytes()
    {
        SkipIfUnixModesUnavailable();
        using ITempDirectory temp = NewTempDirectory();
        string secret = CreateSecretFile(temp, "key.bin", "0600 file"u8.ToArray());

        byte[] bytes = Loader.Load(secret);

        bytes.Should().Equal("0600 file"u8.ToArray());
    }

    [TestMethod]
    public void Load_WhenMissing_ThrowsMissing()
    {
        using ITempDirectory temp = NewTempDirectory();

        Action act = () => Loader.Load(temp.Combine("absent.bin"));

        act.Should().Throw<SecretFileException>()
            .Which.Rejection.Should().Be(SecretFileRejection.Missing);
    }

    [TestMethod]
    public void Load_WhenFileMode0644_ThrowsWrongMode()
    {
        SkipIfUnixModesUnavailable();
        using ITempDirectory temp = NewTempDirectory();
        string dir = CreateDirectory(temp, "vault", Mode0700);
        string secret = Path.Combine(dir, "key.bin");
        File.WriteAllBytes(secret, "loose"u8.ToArray());
        SetMode(secret, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);

        Action act = () => Loader.Load(secret);

        act.Should().Throw<SecretFileException>()
            .Which.Rejection.Should().Be(SecretFileRejection.WrongMode);
    }

    [TestMethod]
    public void Load_WhenParentMode0755_ThrowsWrongMode()
    {
        SkipIfUnixModesUnavailable();
        using ITempDirectory temp = NewTempDirectory();
        string dir = CreateDirectory(temp, "vault", Mode0700 | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        string secret = Path.Combine(dir, "key.bin");
        File.WriteAllBytes(secret, "content"u8.ToArray());
        SetMode(secret, Mode0600);

        Action act = () => Loader.Load(secret);

        act.Should().Throw<SecretFileException>()
            .Which.Rejection.Should().Be(SecretFileRejection.WrongMode);
    }

    [TestMethod]
    public void Load_WhenSymlink_ThrowsIsSymlink()
    {
        SkipIfUnixModesUnavailable();
        using ITempDirectory temp = NewTempDirectory();
        string secret = CreateSecretFile(temp, "real.bin", "target"u8.ToArray());
        string link = temp.Combine("link.bin");
        File.CreateSymbolicLink(link, secret);

        Action act = () => Loader.Load(link);

        act.Should().Throw<SecretFileException>()
            .Which.Rejection.Should().Be(SecretFileRejection.IsSymlink);
    }

    [TestMethod]
    public void TryLoad_WhenMissing_ReturnsFalseWithoutThrowing()
    {
        using ITempDirectory temp = NewTempDirectory();

        bool loaded = Loader.TryLoad(temp.Combine("absent.bin"), out byte[] bytes, out SecretFileRejection rejection);

        loaded.Should().BeFalse();
        bytes.Should().BeEmpty();
        rejection.Should().Be(SecretFileRejection.Missing);
    }

    [TestMethod]
    public void TryLoad_WithValidFile_ReturnsTrueAndNone()
    {
        SkipIfUnixModesUnavailable();
        using ITempDirectory temp = NewTempDirectory();
        string secret = CreateSecretFile(temp, "key.bin", "ok"u8.ToArray());

        bool loaded = Loader.TryLoad(secret, out byte[] bytes, out SecretFileRejection rejection);

        loaded.Should().BeTrue();
        rejection.Should().Be(SecretFileRejection.None);
        bytes.Should().Equal("ok"u8.ToArray());
    }

    [TestMethod]
    public void Load_WhenPathIsADirectory_ThrowsMissing()
    {
        using ITempDirectory temp = NewTempDirectory();
        string dir = CreateDirectory(temp, "vault", Mode0700);
        string inner = CreateDirectory(temp, Path.Combine("vault", "inner"), Mode0600);

        Action act = () => Loader.Load(inner);

        act.Should().Throw<SecretFileException>()
            .Which.Rejection.Should().Be(SecretFileRejection.Missing);
        dir.Should().NotBeEmpty();
    }

    [TestMethod]
    public void Load_WhenPathEndsInSeparator_ThrowsMissing()
    {
        using ITempDirectory temp = NewTempDirectory();
        string dir = CreateDirectory(temp, "vault", Mode0700);

        Action act = () => Loader.Load(dir + Path.DirectorySeparatorChar);

        act.Should().Throw<SecretFileException>()
            .Which.Rejection.Should().Be(SecretFileRejection.Missing);
    }

    [TestMethod]
    public void Load_WhenFileIsEmpty_ReturnsNoBytes()
    {
        SkipIfUnixModesUnavailable();
        using ITempDirectory temp = NewTempDirectory();
        string secret = CreateSecretFile(temp, "empty.bin", []);

        byte[] bytes = Loader.Load(secret);

        bytes.Should().BeEmpty();
    }

    [TestMethod]
    public void Load_WhenFileIsLargerThanOneRead_ReturnsAllBytes()
    {
        SkipIfUnixModesUnavailable();
        using ITempDirectory temp = NewTempDirectory();
        byte[] content = Enumerable.Range(0, 300_000).Select(i => (byte)i).ToArray();
        string secret = CreateSecretFile(temp, "big.bin", content);

        byte[] bytes = Loader.Load(secret);

        bytes.Should().Equal(content);
    }

    [TestMethod]
    public void Load_WhenParentIsALinkToAValidDirectory_ReturnsBytes()
    {
        SkipIfUnixModesUnavailable();
        using ITempDirectory temp = NewTempDirectory();
        string secret = CreateSecretFile(temp, "key.bin", "through link"u8.ToArray());
        string linkedDir = temp.Combine("linked");
        Directory.CreateSymbolicLink(linkedDir, Path.GetDirectoryName(secret) ?? string.Empty);

        byte[] bytes = Loader.Load(Path.Combine(linkedDir, "key.bin"));

        bytes.Should().Equal("through link"u8.ToArray());
    }

    [TestMethod]
    public void Load_WhenDanglingSymlink_ThrowsIsSymlink()
    {
        SkipUnlessLinux();
        using ITempDirectory temp = NewTempDirectory();
        string dir = CreateDirectory(temp, "vault", Mode0700);
        string link = Path.Combine(dir, "key.bin");
        File.CreateSymbolicLink(link, Path.Combine(dir, "absent.bin"));

        Action act = () => Loader.Load(link);

        act.Should().Throw<SecretFileException>()
            .Which.Rejection.Should().Be(SecretFileRejection.IsSymlink);
    }

    [TestMethod]
    public void Load_WhenFifo_ThrowsMissingWithoutBlocking()
    {
        SkipUnlessLinux();
        using ITempDirectory temp = NewTempDirectory();
        string dir = CreateDirectory(temp, "vault", Mode0700);
        string fifo = Path.Combine(dir, "key.bin");
        using (Process mkfifo = Process.Start("mkfifo", ["-m", "600", fifo]))
        {
            mkfifo.WaitForExit();
            mkfifo.ExitCode.Should().Be(0);
        }

        // A FIFO without a writer blocks a plain open or read forever; the loader must not.
        Task<SecretFileRejection> load = Task.Run(() =>
        {
            Loader.TryLoad(fifo, out _, out SecretFileRejection rejection);
            return rejection;
        });

        load.Wait(TimeSpan.FromSeconds(10)).Should().BeTrue("the loader opens with O_NONBLOCK and checks the type");
        load.Result.Should().Be(SecretFileRejection.Missing);
    }

    [TestMethod]
    public void Load_WhenUnixSocket_ThrowsMissing()
    {
        SkipUnlessLinux();
        using ITempDirectory temp = NewTempDirectory();
        string dir = CreateDirectory(temp, "vault", Mode0700);
        string socketPath = Path.Combine(dir, "key.bin");
        using Socket socket = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        socket.Bind(new UnixDomainSocketEndPoint(socketPath));
        SetMode(socketPath, Mode0600);

        Action act = () => Loader.Load(socketPath);

        act.Should().Throw<SecretFileException>()
            .Which.Rejection.Should().Be(SecretFileRejection.Missing);
    }

    [TestMethod]
    public void Load_WhenFileMode0000_ThrowsWrongMode()
    {
        SkipIfUnixModesUnavailable();
        using ITempDirectory temp = NewTempDirectory();
        string secret = CreateSecretFile(temp, "key.bin", "locked"u8.ToArray());
        SetMode(secret, UnixFileMode.None);

        Action act = () => Loader.Load(secret);

        act.Should().Throw<SecretFileException>()
            .Which.Rejection.Should().Be(SecretFileRejection.WrongMode);
    }

    [TestMethod]
    public void Load_WhenParentIsNotSearchable_ThrowsWrongMode()
    {
        SkipUnlessLinux();
        using ITempDirectory temp = NewTempDirectory();
        string secret = CreateSecretFile(temp, "key.bin", "hidden"u8.ToArray());
        string dir = Path.GetDirectoryName(secret) ?? string.Empty;
        SetMode(dir, Mode0600);
        try
        {
            Action act = () => Loader.Load(secret);

            act.Should().Throw<SecretFileException>()
                .Which.Rejection.Should().Be(SecretFileRejection.WrongMode);
        }
        finally
        {
            SetMode(dir, Mode0700);
        }
    }

    [TestMethod]
    public void Load_WhenAncestorIsMissing_ThrowsMissing()
    {
        using ITempDirectory temp = NewTempDirectory();

        Action act = () => Loader.Load(Path.Combine(temp.Combine("absent-dir"), "key.bin"));

        act.Should().Throw<SecretFileException>()
            .Which.Rejection.Should().Be(SecretFileRejection.Missing);
    }

    [TestMethod]
    public void Load_WhenAncestorIsAFile_ThrowsMissing()
    {
        SkipIfUnixModesUnavailable();
        using ITempDirectory temp = NewTempDirectory();
        string secret = CreateSecretFile(temp, "key.bin", "file"u8.ToArray());

        Action act = () => Loader.Load(Path.Combine(secret, "key.bin"));

        act.Should().Throw<SecretFileException>()
            .Which.Rejection.Should().Be(SecretFileRejection.Missing);
    }

    private string CreateSecretFile(ITempDirectory temp, string name, byte[] content)
    {
        string dir = CreateDirectory(temp, "vault", Mode0700);
        string path = Path.Combine(dir, name);
        File.WriteAllBytes(path, content);
        SetMode(path, Mode0600);
        return path;
    }

    private static string CreateDirectory(ITempDirectory temp, string name, UnixFileMode mode)
    {
        string dir = temp.Combine(name);
        Directory.CreateDirectory(dir);
        SetMode(dir, mode);
        return dir;
    }

    private static void SetMode(string path, UnixFileMode mode)
    {
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, mode);
        }
    }

    private static void SkipUnlessLinux()
    {
        if (!OperatingSystem.IsLinux())
        {
            Assert.Inconclusive("The descriptor-based checks run on Linux only.");
        }
    }

    private static void SkipIfUnixModesUnavailable()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("Unix file-mode custody checks are not applicable on Windows.");
        }
    }
}
