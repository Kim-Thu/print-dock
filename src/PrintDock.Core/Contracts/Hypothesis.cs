namespace PrintDock.Core.Contracts;

/// <summary>
/// Evidence-based root-cause hypothesis (engine in issue #9). Unknown is a
/// valid outcome: a hypothesis with low confidence and missing evidence is
/// more honest than a guessed cause.
/// </summary>
public sealed record Hypothesis
{
    public Hypothesis(
        string id,
        string title,
        string explanation,
        double confidence,
        IReadOnlyList<Evidence> supportingEvidence,
        IReadOnlyList<Evidence> contradictingEvidence,
        IReadOnlyList<string> missingEvidence,
        string? recommendedAction = null)
    {
        Id = Guard.NotNullOrWhiteSpace(id, nameof(id));
        Title = Guard.NotNullOrWhiteSpace(title, nameof(title));
        Explanation = Guard.NotNullOrWhiteSpace(explanation, nameof(explanation));
        if (double.IsNaN(confidence) || confidence < 0 || confidence > 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(confidence), confidence, "Confidence must be between 0 and 1.");
        }

        Confidence = confidence;
        SupportingEvidence = Guard.Copy(supportingEvidence, nameof(supportingEvidence));
        ContradictingEvidence = Guard.Copy(contradictingEvidence, nameof(contradictingEvidence));
        MissingEvidence = Guard.Copy(missingEvidence, nameof(missingEvidence));
        RecommendedAction = string.IsNullOrWhiteSpace(recommendedAction) ? null : recommendedAction.Trim();
    }

    public string Id { get; }

    public string Title { get; }

    public string Explanation { get; }

    public double Confidence { get; }

    public IReadOnlyList<Evidence> SupportingEvidence { get; }

    public IReadOnlyList<Evidence> ContradictingEvidence { get; }

    public IReadOnlyList<string> MissingEvidence { get; }

    /// <summary>Safe next action for the user/UI; never an automatic mutation.</summary>
    public string? RecommendedAction { get; }
}
