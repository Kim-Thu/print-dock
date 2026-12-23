using System.Text.Json;
using PrintDock.Core.Contracts;

namespace PrintDock.Core.Tests;

/// <summary>
/// Failure-scenario fixtures (issue #15): serialized DiagnosticSession files
/// shared by both OS lanes. They must load through the real contracts, keep
/// one correlation id per session, and never contain credential material.
/// </summary>
public sealed class FixtureTests
{
    private static string[] FixtureFiles()
    {
        string directory = Path.Combine(AppContext.BaseDirectory, "Fixtures");
        Assert.True(Directory.Exists(directory), $"Fixtures directory missing: {directory}");
        return Directory.GetFiles(directory, "*.json");
    }

    [Fact]
    public void Fixtures_AtLeastEightScenarios()
    {
        Assert.True(FixtureFiles().Length >= 8, "Phase 0 requires at least 8 failure-scenario fixtures.");
    }

    [Fact]
    public void Fixtures_AllLoadAndKeepInvariants()
    {
        foreach (string file in FixtureFiles())
        {
            string json = File.ReadAllText(file);
            DiagnosticSession? session = JsonSerializer.Deserialize<DiagnosticSession>(json, PrintDockJson.Options);

            Assert.NotNull(session);
            Assert.NotEmpty(session.Results);
            Assert.All(session.Results, result => Assert.Equal(session.Id, result.CorrelationId));
            Assert.DoesNotContain("password", json, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Bearer", json, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Fixtures_CoverUnsupportedAndContradictoryEvidence()
    {
        List<DiagnosticSession> sessions = FixtureFiles()
            .Select(file => JsonSerializer.Deserialize<DiagnosticSession>(
                File.ReadAllText(file), PrintDockJson.Options)!)
            .ToList();

        Assert.Contains(sessions, session => session.Results.Any(
            result => result.Status is DiagnosticStatus.Unsupported or DiagnosticStatus.Unavailable));
        Assert.Contains(sessions, session =>
            session.Results.Any(result => result.Status == DiagnosticStatus.Pass) &&
            session.Results.Any(result => result.Status is DiagnosticStatus.Fail or DiagnosticStatus.Warning));
        Assert.Contains(sessions, session => session.Results.Any(result => result.Error?.NativeCode is not null));
    }
}
