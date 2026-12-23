using System.Globalization;
using System.Text;
using System.Text.Json;
using PrintDock.Core.Contracts;

namespace PrintDock.Application.Observability;

/// <summary>Exports a <see cref="SupportReport"/> as JSON and human-readable Markdown.</summary>
public static class SupportReportExporter
{
    public static string ToJson(SupportReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        return JsonSerializer.Serialize(report, PrintDockJson.Options);
    }

    public static string ToMarkdown(SupportReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        StringBuilder builder = new();
        builder.AppendLine("# PrintDock support report");
        builder.AppendLine();
        builder.AppendLine(CultureInfo.InvariantCulture, $"- Generated (UTC): {report.GeneratedAtUtc:yyyy-MM-dd HH:mm:ss}");
        builder.AppendLine(CultureInfo.InvariantCulture, $"- App version: {report.AppVersion}");
        builder.AppendLine(CultureInfo.InvariantCulture, $"- OS: {report.OperatingSystem} ({report.Platform})");
        builder.AppendLine(CultureInfo.InvariantCulture, $"- Target: {report.Target ?? "not available"}");
        builder.AppendLine(CultureInfo.InvariantCulture, $"- Redaction: {report.RedactionNote}");
        builder.AppendLine();

        builder.AppendLine("## Diagnostic session");
        builder.AppendLine();
        if (report.Session is null)
        {
            builder.AppendLine("Not available (partial data).");
        }
        else
        {
            DiagnosticSession session = report.Session;
            builder.AppendLine(CultureInfo.InvariantCulture, $"- Session/correlation id: {session.Id}");
            builder.AppendLine(CultureInfo.InvariantCulture, $"- Started (UTC): {session.StartedAtUtc:yyyy-MM-dd HH:mm:ss}");
            builder.AppendLine();
            builder.AppendLine("### Probes");
            builder.AppendLine();
            if (session.Results.Count == 0)
            {
                builder.AppendLine("No probe results recorded.");
            }

            foreach (DiagnosticResult result in session.Results)
            {
                builder.AppendLine(CultureInfo.InvariantCulture,
                    $"- `{result.Id}` {result.Status}: {result.Summary}");
                if (result.Error is not null)
                {
                    builder.AppendLine(CultureInfo.InvariantCulture,
                        $"  - Error: {result.Error.Source}/{result.Error.Operation} {result.Error.NativeCodeHex ?? string.Empty} {result.Error.SafeMessage}");
                }
            }

            builder.AppendLine();
            builder.AppendLine("### Hypotheses");
            builder.AppendLine();
            if (session.Hypotheses.Count == 0)
            {
                builder.AppendLine("No hypotheses recorded.");
            }

            foreach (Hypothesis hypothesis in session.Hypotheses)
            {
                builder.AppendLine(CultureInfo.InvariantCulture,
                    $"- {hypothesis.Title} (confidence {hypothesis.Confidence:0.00}): {hypothesis.Explanation}");
            }
        }

        builder.AppendLine();
        builder.AppendLine("## Repairs");
        builder.AppendLine();
        if (report.Repairs.Count == 0)
        {
            builder.AppendLine("No repairs recorded.");
        }

        foreach (RepairResult repair in report.Repairs)
        {
            builder.AppendLine(CultureInfo.InvariantCulture,
                $"- `{repair.Id}` {repair.Status} (verified: {repair.Verified}): {repair.Summary}");
        }

        builder.AppendLine();
        builder.AppendLine("## Session log");
        builder.AppendLine();
        if (report.Events.Count == 0)
        {
            builder.AppendLine("No log events recorded.");
        }

        foreach (SessionLogEvent logEvent in report.Events)
        {
            builder.AppendLine(CultureInfo.InvariantCulture,
                $"- {logEvent.TimestampUtc:HH:mm:ss} [{logEvent.Phase}] {logEvent.Component}/{logEvent.ActionId} {logEvent.Status} (correlation {logEvent.CorrelationId})");
        }

        return builder.ToString();
    }
}
