using PrintDock.Core.Capabilities;
using PrintDock.Core.Contracts;
using PrintDock.Core.Targets;
using PrintDock.Platform.Windows.Printing;

namespace PrintDock.Platform.Windows.Tests;

public sealed class WindowsRemoteShareTests
{
    private static readonly Guid Session = Guid.Parse("11111111-2222-3333-4444-555555555555");
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 4, 30, 0, TimeSpan.Zero);
    private static readonly SmbPrinterTarget Target = new(
        ServerTarget.Parse("print-server"), PrinterShareName.Parse("HP LaserJet"));

    private static (IReadOnlyList<DiagnosticResult>, RemoteShareSnapshot) Map(RawRemoteShareState raw) =>
        WindowsRemoteShareMapper.Map(raw, Target, Session, Now, TimeSpan.Zero);

    [Fact]
    public void EnumerationSuccessConnectFail_KeepsBothEvidence()
    {
        RawRemoteShareState raw = new(
            new[] { new RemoteShareInfo(@"\\print-server\HP LaserJet", "HP LaserJet", "Driver", 0) },
            null, true, 5, null);

        (IReadOnlyList<DiagnosticResult> results, RemoteShareSnapshot snapshot) = Map(raw);

        Assert.True(snapshot.ExactShareFound);
        Assert.Equal(DiagnosticStatus.Pass,
            results.Single(r => r.Id.Value == "PRINT.REMOTE_SHARES").Status);
        DiagnosticResult connection = results.Single(r => r.Id.Value == "PRINT.CONNECTION_EXISTS");
        Assert.Equal(DiagnosticStatus.Fail, connection.Status);
        Assert.Equal("ERROR_ACCESS_DENIED", connection.Error?.SymbolicName);
    }

    [Theory]
    [InlineData(5, "ERROR_ACCESS_DENIED")]
    [InlineData(1801, "ERROR_INVALID_PRINTER_NAME")]
    [InlineData(67, "ERROR_BAD_NET_NAME")]
    [InlineData(53, "ERROR_BAD_NETPATH")]
    [InlineData(1722, "RPC_S_SERVER_UNAVAILABLE")]
    [InlineData(1326, "ERROR_LOGON_FAILURE")]
    public void NativeErrorMapping_DistinguishesCauses(int code, string symbolic)
    {
        SystemError error = WindowsRemoteShareMapper.MapError("open-printer", code);

        Assert.Equal(code, error.NativeCode);
        Assert.Equal(symbolic, error.SymbolicName);
    }

    [Fact]
    public void ShareNotListed_EnumerationWarningAndAddressabilityFail()
    {
        RawRemoteShareState raw = new(
            new[] { new RemoteShareInfo(@"\\print-server\Other", "Other", "Driver", 0) },
            null, true, 1801, null);

        (IReadOnlyList<DiagnosticResult> results, RemoteShareSnapshot snapshot) = Map(raw);

        Assert.False(snapshot.ExactShareFound);
        Assert.Equal(DiagnosticStatus.Warning,
            results.Single(r => r.Id.Value == "PRINT.REMOTE_SHARES").Status);
        Assert.Equal(DiagnosticStatus.Fail,
            results.Single(r => r.Id.Value == "PRINT.CONNECTION_EXISTS").Status);
    }

    [Fact]
    public void AddressableShare_Pass()
    {
        RawRemoteShareState raw = new(
            new[] { new RemoteShareInfo(@"\\print-server\HP LaserJet", "HP LaserJet", "Driver", 0) },
            null, true, null, 0);

        (IReadOnlyList<DiagnosticResult> results, _) = Map(raw);

        Assert.All(results, r => Assert.Equal(DiagnosticStatus.Pass, r.Status));
    }
}
