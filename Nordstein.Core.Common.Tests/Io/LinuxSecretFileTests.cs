using AwesomeAssertions;
using Nordstein.Core.Common.Io;
using Nordstein.Core.Common.Io.Internal;

namespace Nordstein.Core.Common.Tests.Io;

[TestClass]
public sealed class LinuxSecretFileTests
{
    private const int Regular0600 = 0x8000 | 0x180;
    private const int Directory0700 = 0x4000 | 0x1C0;

    [TestMethod]
    [DataRow(2, SecretFileRejection.Missing, DisplayName = "ENOENT")]
    [DataRow(40, SecretFileRejection.IsSymlink, DisplayName = "ELOOP")]
    [DataRow(6, SecretFileRejection.Missing, DisplayName = "ENXIO (socket)")]
    [DataRow(19, SecretFileRejection.Missing, DisplayName = "ENODEV")]
    public void RejectionForOpenError_MapsKnownErrno(int errno, SecretFileRejection expected)
    {
        LinuxSecretFile.RejectionForOpenError(errno).Should().Be(expected);
    }

    [TestMethod]
    [DataRow(1, DisplayName = "EPERM")]
    [DataRow(13, DisplayName = "EACCES")]
    [DataRow(5, DisplayName = "EIO")]
    [DataRow(24, DisplayName = "EMFILE")]
    public void RejectionForOpenError_LeavesOthersUndecided(int errno)
    {
        LinuxSecretFile.RejectionForOpenError(errno).Should().BeNull();
    }

    [TestMethod]
    public void Check_WithRegular0600In0700_Passes()
    {
        LinuxSecretFile.Check(Regular0600, Directory0700).Should().Be(SecretFileRejection.None);
    }

    [TestMethod]
    [DataRow(0x4000 | 0x180, DisplayName = "directory")]
    [DataRow(0x1000 | 0x180, DisplayName = "FIFO")]
    [DataRow(0x2000 | 0x180, DisplayName = "character device")]
    [DataRow(0x6000 | 0x180, DisplayName = "block device")]
    [DataRow(0xC000 | 0x180, DisplayName = "socket")]
    [DataRow(0xA000 | 0x180, DisplayName = "symbolic link")]
    public void Check_WithNonRegularType_IsMissing(int fileMode)
    {
        LinuxSecretFile.Check(fileMode, Directory0700).Should().Be(SecretFileRejection.Missing);
    }

    [TestMethod]
    [DataRow(0x8000 | 0x1A4, Directory0700, DisplayName = "file 0644")]
    [DataRow(0x8000 | 0x100, Directory0700, DisplayName = "file 0400")]
    [DataRow(0x8000 | 0x980, Directory0700, DisplayName = "file 04600 (setuid)")]
    [DataRow(Regular0600, 0x4000 | 0x1ED, DisplayName = "directory 0755")]
    [DataRow(Regular0600, 0x4000 | 0x3C0, DisplayName = "directory 01700 (sticky)")]
    public void Check_WithWrongPermissionBits_IsWrongMode(int fileMode, int directoryMode)
    {
        LinuxSecretFile.Check(fileMode, directoryMode).Should().Be(SecretFileRejection.WrongMode);
    }
}
