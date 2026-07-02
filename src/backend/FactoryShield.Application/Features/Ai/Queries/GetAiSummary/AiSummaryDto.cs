namespace FactoryShield.Application.Features.Ai.Queries.GetAiSummary;

/// <summary>
/// Response body for <c>GET /v1/incidents/{incidentId}/ai-summary</c>
/// (Monitoring &amp; Governance Spec §9.8.4 — AI Output Governance).
/// </summary>
/// <remarks>
/// <para>
/// <strong>Wire shape.</strong> The body carries the latest AI output
/// row for the case plus the latest AI feedback attached to it. Both
/// <see cref="LatestAiOutput"/> and <see cref="LatestAiFeedback"/> may
/// be <c>null</c> when the case has no AI activity yet; the controller
/// renders this state as <c>404 Not Found</c>.
/// </para>
/// </remarks>
public sealed record AiSummaryDto(
    Guid IncidentId,
    Guid TenantId,
    AiOutputDto? LatestAiOutput,
    AiFeedbackDto? LatestAiFeedback);

/// <summary>
/// AI-output row projection. Mirrors the canonical fields the §9.8.4
/// widget needs to render the prompt + response + governance
/// provenance without a follow-up detail fetch.
/// </summary>
public sealed record AiOutputDto(
    Guid Id,
    Guid CaseId,
    string CapabilityName,
    string PromptText,
    string ResponseText,
    string? ConfidenceLevel,
    int GovernanceSchemaVersion,
    DateTime GeneratedAt);

/// <summary>
/// AI-feedback row projection. Mirrors the canonical fields the §9.8.4
/// widget needs to render the reviewer's accept / reject decision and
/// the rationale (when provided).
/// </summary>
public sealed record AiFeedbackDto(
    Guid Id,
    Guid AiOutputId,
    Guid ReviewerUserId,
    bool Accepted,
    string? Rationale,
    DateTime SubmittedAt);