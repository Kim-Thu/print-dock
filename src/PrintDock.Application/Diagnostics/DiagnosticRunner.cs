using PrintDock.Application.Observability;
using PrintDock.Core;
using PrintDock.Core.Capabilities;
using PrintDock.Core.Contracts;
using PrintDock.Core.Targets;
using PrintDock.Diagnostics.Hypotheses;
using PrintDock.Diagnostics.Network;

namespace PrintDock.Application.Diagnostics;

public enum DiagnosticStage
{
    Validating,
    Environment,
    Resolving,
    Reachability,
    SmbPort,
    LocalPrint,
    RemoteShare,
    Hypotheses,
    Completed,
}

public sealed record DiagnosticProgress(DiagnosticStage Stage, DiagnosticResult? Result);

public sealed record DiagnosticRunOutcome(
    DiagnosticSession Session,
    IReadOnlyList<SessionLogEvent> Events,
    string? InputError);

/// <summary>
/// Real diagnostic pipeline behind the UI: validate -> environment ->
/// resolve -> reachability -> TCP/445 -> local print subsystem -> remote
/// share -> hypotheses. Read-only; platform capabilities are optional seams
/// registered by the composition root for the host OS. Progress is reported
/// per probe so the UI never freezes, and cancellation stops the run.
/// </summary>
public sealed class DiagnosticRunner
{
    private readonly HostResolutionProbe _resolution;
    private readonly ReachabilityProbe _reachability;
    private readonly TcpProbe _tcp;
    private readonly HypothesisEngine _hypotheses;
    private readonly IEnvironmentCollector? _environment;
    private readonly ILinuxCapabilityCollector? _linuxCapabilities;
    private readonly ILocalPrintInspector? _localPrint;
    private readonly ICupsInspector? _cups;
    private readonly IRemoteShareInspector? _remoteShares;
    private readonly ILinuxRemoteInspector? _linuxRemote;
    private readonly TimeProvider _timeProvider;

    public DiagnosticRunner(
        HostResolutionProbe resolution,
        ReachabilityProbe reachability,
        TcpProbe tcp,
        HypothesisEngine hypotheses,
        IEnvironmentCollector? environment = null,
        ILinuxCapabilityCollector? linuxCapabilities = null,
        ILocalPrintInspector? localPrint = null,
        ICupsInspector? cups = null,
        IRemoteShareInspector? remoteShares = null,
        ILinuxRemoteInspector? linuxRemote = null,
        TimeProvider? timeProvider = null)
    {
        _resolution = resolution ?? throw new ArgumentNullException(nameof(resolution));
        _reachability = reachability ?? throw new ArgumentNullException(nameof(reachability));
        _tcp = tcp ?? throw new ArgumentNullException(nameof(tcp));
        _hypotheses = hypotheses ?? throw new ArgumentNullException(nameof(hypotheses));
        _environment = environment;
        _linuxCapabilities = linuxCapabilities;
        _localPrint = localPrint;
        _cups = cups;
        _remoteShares = remoteShares;
        _linuxRemote = linuxRemote;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<DiagnosticRunOutcome> RunSmbAsync(
        string serverInput,
        string shareInput,
        IProgress<DiagnosticProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        Guid sessionId = Guid.NewGuid();
        DateTimeOffset started = _timeProvider.GetUtcNow();
        InMemorySessionLog log = new();
        List<DiagnosticResult> results = new();
        PlatformKind platform = OperatingSystem.IsWindows() ? PlatformKind.Windows : PlatformKind.Linux;

        void Report(DiagnosticStage stage, DiagnosticResult? result)
        {
            if (result is not null)
            {
                results.Add(result);
                log.Write(new SessionLogEvent(
                    _timeProvider.GetUtcNow(), sessionId, "diagnostics", result.Id.Value,
                    SessionPhase.Diagnostic,
                    result.Status == DiagnosticStatus.Fail ? LogStatus.Failed : LogStatus.Completed,
                    new Dictionary<string, string> { ["status"] = result.Status.ToString() },
                    result.Error, result.Duration, null, null));
            }

            progress?.Report(new DiagnosticProgress(stage, result));
        }

        progress?.Report(new DiagnosticProgress(DiagnosticStage.Validating, null));
        if (!ServerTarget.TryParse(serverInput, out ServerTarget? server, out string serverError))
        {
            return Finish(sessionId, platform, started, results, log, serverError);
        }

        if (!PrinterShareName.TryParse(shareInput, out PrinterShareName? share, out string shareError))
        {
            return Finish(sessionId, platform, started, results, log, shareError);
        }

        SmbPrinterTarget target = new(server!, share!);
        cancellationToken.ThrowIfCancellationRequested();

        progress?.Report(new DiagnosticProgress(DiagnosticStage.Environment, null));
        if (_environment is not null)
        {
            (DiagnosticResult envResult, _) = await _environment
                .CollectAsync(sessionId, cancellationToken).ConfigureAwait(false);
            Report(DiagnosticStage.Environment, envResult);
        }

        if (_linuxCapabilities is not null)
        {
            (IReadOnlyList<DiagnosticResult> capabilityResults, _) = await _linuxCapabilities
                .CollectAsync(sessionId, cancellationToken).ConfigureAwait(false);
            foreach (DiagnosticResult result in capabilityResults)
            {
                Report(DiagnosticStage.Environment, result);
            }
        }

        progress?.Report(new DiagnosticProgress(DiagnosticStage.Resolving, null));
        (DiagnosticResult resolveResult, System.Net.IPAddress[] addresses) = await _resolution
            .RunAsync(target.Server, sessionId, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        Report(DiagnosticStage.Resolving, resolveResult);

        if (addresses.Length > 0)
        {
            progress?.Report(new DiagnosticProgress(DiagnosticStage.Reachability, null));
            DiagnosticResult reachability = await _reachability
                .RunAsync(addresses[0], sessionId, cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            Report(DiagnosticStage.Reachability, reachability);

            progress?.Report(new DiagnosticProgress(DiagnosticStage.SmbPort, null));
            DiagnosticResult tcp = await _tcp
                .RunAsync(addresses[0], sessionId, cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            Report(DiagnosticStage.SmbPort, tcp);
        }

        progress?.Report(new DiagnosticProgress(DiagnosticStage.LocalPrint, null));
        if (_localPrint is not null)
        {
            (IReadOnlyList<DiagnosticResult> localResults, _) = await _localPrint
                .InspectAsync(sessionId, target, cancellationToken).ConfigureAwait(false);
            foreach (DiagnosticResult result in localResults)
            {
                Report(DiagnosticStage.LocalPrint, result);
            }
        }

        if (_cups is not null)
        {
            (IReadOnlyList<DiagnosticResult> cupsResults, _) = await _cups
                .InspectAsync(sessionId, cancellationToken).ConfigureAwait(false);
            foreach (DiagnosticResult result in cupsResults)
            {
                Report(DiagnosticStage.LocalPrint, result);
            }
        }

        progress?.Report(new DiagnosticProgress(DiagnosticStage.RemoteShare, null));
        if (_remoteShares is not null)
        {
            (IReadOnlyList<DiagnosticResult> remoteResults, _) = await _remoteShares
                .InspectAsync(target, sessionId, cancellationToken).ConfigureAwait(false);
            foreach (DiagnosticResult result in remoteResults)
            {
                Report(DiagnosticStage.RemoteShare, result);
            }
        }

        if (_linuxRemote is not null)
        {
            IReadOnlyList<DiagnosticResult> remoteResults = await _linuxRemote
                .InspectSmbAsync(target, sessionId, cancellationToken).ConfigureAwait(false);
            foreach (DiagnosticResult result in remoteResults)
            {
                Report(DiagnosticStage.RemoteShare, result);
            }
        }

        progress?.Report(new DiagnosticProgress(DiagnosticStage.Hypotheses, null));
        DiagnosticRunOutcome outcome = Finish(sessionId, platform, started, results, log, null);
        progress?.Report(new DiagnosticProgress(DiagnosticStage.Completed, null));
        return outcome;
    }

    private DiagnosticRunOutcome Finish(
        Guid sessionId,
        PlatformKind platform,
        DateTimeOffset started,
        List<DiagnosticResult> results,
        InMemorySessionLog log,
        string? inputError)
    {
        IReadOnlyList<Hypothesis> hypotheses = _hypotheses.Analyze(results, inputError);
        DiagnosticSession session = new(
            sessionId, platform, started, _timeProvider.GetUtcNow(), results, hypotheses);
        return new DiagnosticRunOutcome(session, log.Events, inputError);
    }
}
