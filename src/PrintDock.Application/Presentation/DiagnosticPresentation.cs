using PrintDock.Core.Contracts;

namespace PrintDock.Application.Presentation;

public enum DiagnosticUiState
{
    Idle,
    Validating,
    Diagnosing,
    AwaitingConfirmation,
    Repairing,
    Verifying,
    Completed,
    Cancelled,
    PartialFailure,
}

/// <summary>One result row. Simple view never shows raw error codes/stack traces;
/// technical view shows stable probe ID, timing, native error and evidence.</summary>
public sealed record ResultRow(
    string Layer,
    string SimpleText,
    string TechnicalText,
    DiagnosticStatus Status)
{
    public static ResultRow From(DiagnosticResult result)
    {
        string layer = result.Id.Value switch
        {
            "NET.RESOLVE_HOST" => "Máy chủ",
            "NET.REACHABILITY" => "Mạng",
            "NET.TCP_445" => "SMB",
            "NET.IPP_ENDPOINT" => "IPP",
            "PRINT.LOCAL_SPOOLER" or "PRINT.SERVICE_STATUS" => "Dịch vụ in cục bộ",
            "PRINT.LOCAL_INVENTORY" or "PRINT.INVENTORY" => "Máy in đã cài",
            "PRINT.CONNECTION" or "PRINT.CONNECTION_EXISTS" => "Kết nối máy in",
            "PRINT.REMOTE_SHARES" => "Chia sẻ máy in",
            "PRINT.DRIVER" => "Driver",
            "PRINT.QUEUE" or "LINUX.CUPS.QUEUE_STATE" => "Hàng đợi in",
            _ => "Kiểm tra",
        };
        string simple = result.Status switch
        {
            DiagnosticStatus.Pass => $"{layer}: ổn",
            DiagnosticStatus.Fail => $"{layer}: có vấn đề",
            DiagnosticStatus.Warning => $"{layer}: cần chú ý",
            DiagnosticStatus.Unsupported => $"{layer}: không áp dụng trên hệ điều hành này",
            DiagnosticStatus.Unavailable => $"{layer}: chưa khả dụng trên máy này",
            DiagnosticStatus.Skipped => $"{layer}: đã bỏ qua",
            _ => $"{layer}: chưa xác định",
        };
        string technical =
            $"{result.Id} [{result.Status}] {result.Summary} " +
            $"({result.Duration.TotalMilliseconds:0} ms)" +
            (result.Error is null
                ? string.Empty
                : $" error={result.Error.Source}/{result.Error.Operation} " +
                  $"{result.Error.NativeCodeHex ?? string.Empty} {result.Error.SymbolicName ?? string.Empty}") +
            (result.Evidence.Count == 0
                ? string.Empty
                : " evidence=" + string.Join("; ",
                    result.Evidence.Select(e => $"{e.Key}={e.Value ?? e.Summary}")));
        return new ResultRow(layer, simple, technical, result.Status);
    }
}

public sealed record HypothesisRow(string Title, string Explanation, string ConfidenceText, string? RecommendedAction)
{
    public static HypothesisRow From(Hypothesis hypothesis) => new(
        hypothesis.Title,
        hypothesis.Explanation,
        $"{hypothesis.Confidence:P0}",
        hypothesis.RecommendedAction);
}
