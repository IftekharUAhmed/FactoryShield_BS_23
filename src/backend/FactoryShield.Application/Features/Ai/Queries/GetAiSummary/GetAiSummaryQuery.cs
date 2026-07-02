using MediatR;

namespace FactoryShield.Application.Features.Ai.Queries.GetAiSummary;

/// <summary>
/// Read-side query that returns the latest AI summary pair
/// (latest AI output + latest AI feedback) for a single case —
/// <c>GET /v1/incidents/{incidentId}/ai-summary</c>
/// (Monitoring &amp; Governance Spec §9.8.4).
/// </summary>
/// <remarks>
/// <para>
/// <strong>Tenant scoping.</strong> The <see cref="TenantId"/> field
/// is stamped from the JWT <c>tenant_id</c> claim at the controller
/// layer; the handler does not accept a query-parameter override.
/// </para>
/// <para>
/// <strong>Phase 1 surface.</strong> The <c>ai_output</c> /
/// <c>ai_feedback</c> tables are not part of the Phase 1 schema. The
/// repository method returns a tenant + case existence check now and
/// surfaces a <c>null</c> pair when no AI summary has been recorded
/// yet — the controller renders this as a stable <c>404 Not Found</c>
/// "no AI summary available for this case yet".
/// </para>
/// </remarks>
public sealed record GetAiSummaryQuery(
    Guid TenantId,
    Guid IncidentId) : IRequest<AiSummaryDto?>;