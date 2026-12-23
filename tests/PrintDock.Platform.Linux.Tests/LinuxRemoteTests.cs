using System.Net;
using PrintDock.Core.Contracts;
using PrintDock.Core.Targets;
using PrintDock.Platform.Linux.Processes;
using PrintDock.Platform.Linux.Remote;

namespace PrintDock.Platform.Linux.Tests;

public sealed class LinuxRemoteTests
{
    private static readonly Guid Session = Guid.Parse("11111111-2222-3333-4444-555555555555");
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 4, 30, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("ipp://printer.local/ipp/print", false, 631)]
    [InlineData("ipps://192.168.1.50:631/ipp/print", true, 631)]
    [InlineData("ipp://printer.local:8631/custom", false, 8631)]
    public void IppTarget_ValidUris_Parse(string input, bool tls, int port)
    {
        Assert.True(IppPrinterTarget.TryParse(input, out IppPrinterTarget? target, out _));
        Assert.Equal(tls, target!.UseTls);
        Assert.Equal(port, target.Port);
    }

    [Theory]
    [InlineData("http://printer.local/ipp/print")]
    [InlineData("ipp://user:secret@printer.local/ipp/print")]
    [InlineData("ipp://printer.local/ipp;rm")]
    [InlineData("")]
    public void IppTarget_InvalidOrCredentialUris_Rejected(string input)
    {
        Assert.False(IppPrinterTarget.TryParse(input, out _, out _));
    }

    [Fact]
    public void IppMapper_AuthFailureDistinctFromNetworkFailure()
    {
        Assert.True(IppPrinterTarget.TryParse(
            "ipp://printer.local/ipp/print", out IppPrinterTarget? target, out _));

        IReadOnlyList<DiagnosticResult> auth = LinuxRemoteMapper.MapIpp(
            new RawIppState(true, 401, null, null), target!, Session, Now, TimeSpan.Zero);
        IReadOnlyList<DiagnosticResult> network = LinuxRemoteMapper.MapIpp(
            new RawIppState(false, null, null, "network"), target!, Session, Now, TimeSpan.Zero);

        Assert.Equal(DiagnosticStatus.Pass,
            auth.Single(r => r.Id.Value == "NET.IPP_ENDPOINT").Status);
        Assert.Equal("HTTP_UNAUTHORIZED",
            auth.Single(r => r.Id.Value == "PRINT.CONNECTION_EXISTS").Error?.SymbolicName);
        Assert.Equal(DiagnosticStatus.Fail,
            network.Single(r => r.Id.Value == "NET.IPP_ENDPOINT").Status);
        Assert.Equal(DiagnosticStatus.Skipped,
            network.Single(r => r.Id.Value == "PRINT.CONNECTION_EXISTS").Status);
    }

    [Fact]
    public async Task IppTransport_FakeHandler_ParsesStatus()
    {
        Assert.True(IppPrinterTarget.TryParse(
            "ipp://printer.local/ipp/print", out IppPrinterTarget? target, out _));
        HttpIppTransport transport = new(new FakeHandler());

        RawIppState raw = await transport.GetPrinterAttributesAsync(
            target!, TimeSpan.FromSeconds(5), CancellationToken.None);

        Assert.True(raw.EndpointReachable);
        Assert.Equal(200, raw.HttpStatus);
        Assert.Equal(0, raw.IppStatus);
    }

    private sealed class FakeHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            byte[] body = { 0x02, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x01, 0x03 };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(body),
            });
        }
    }

    [Fact]
    public void SmbShareList_ParsesPrinterShares()
    {
        ProcessRunResult result = new(
            0,
            "Disk|share|comment\nPrinter|HP LaserJet|office\nIPC|IPC$|IPC Service\n",
            string.Empty, false);

        (IReadOnlyList<string>? shares, string? status) = SmbClientTransport.ParseShareList(result);

        Assert.Null(status);
        Assert.Contains("HP LaserJet", shares!);
    }

    [Theory]
    [InlineData("NT_STATUS_ACCESS_DENIED", "ERROR_ACCESS_DENIED")]
    [InlineData("NT_STATUS_BAD_NETWORK_NAME", "ERROR_BAD_NET_NAME")]
    [InlineData("NT_STATUS_LOGON_FAILURE", "ERROR_LOGON_FAILURE")]
    [InlineData("NT_STATUS_CONNECTION_REFUSED", "ERROR_CONNECTION_REFUSED")]
    public void SmbMapper_NtStatusMapping(string ntStatus, string symbolic)
    {
        SmbPrinterTarget target = new(
            ServerTarget.Parse("print-server"), PrinterShareName.Parse("HP LaserJet"));
        RawSmbState raw = new(true, new[] { "HP LaserJet" }, null, ntStatus);

        IReadOnlyList<DiagnosticResult> results =
            LinuxRemoteMapper.MapSmb(raw, target, Session, Now, TimeSpan.Zero);

        Assert.Equal(DiagnosticStatus.Pass,
            results.Single(r => r.Id.Value == "PRINT.REMOTE_SHARES").Status);
        Assert.Equal(symbolic,
            results.Single(r => r.Id.Value == "PRINT.CONNECTION_EXISTS").Error?.SymbolicName);
    }

    [Fact]
    public void SmbMapper_ClientMissing_Unavailable()
    {
        SmbPrinterTarget target = new(
            ServerTarget.Parse("print-server"), PrinterShareName.Parse("HP LaserJet"));

        IReadOnlyList<DiagnosticResult> results = LinuxRemoteMapper.MapSmb(
            new RawSmbState(false, null, null, null), target, Session, Now, TimeSpan.Zero);

        Assert.Equal(DiagnosticStatus.Unavailable,
            results.Single(r => r.Id.Value == "PRINT.REMOTE_SHARES").Status);
    }
}
