using MediatR;

namespace FactoryShield.Application.Features.Incidents.Queries.GetIncidentById;

/// <summary>
/// Read-side query that returns the full detail projection of a
/// single incident case. Maps to <c>GET /v1/incidents/{incidentId}</c>
/// (api-contracts-incident.md §4.4).
/// </summary>
/// <remarks>
/// <para>
/// <strong>Why the return type is nullable.</strong> When the case
/// does not exist OR is not visible to the caller's tenant, the
/// handler returns <c>null</c> and the controller renders HTTP 404
/// — information-hiding per §1.3.1 of every api-contracts doc.
/// Returning <c>null</c> (instead of throwing) lets the controller
/// distinguish "not found / not visible" (404) from "server error"
/// (500) without coupling the API layer to a domain exception type.
/// </para>
/// <para>
/// <strong>Why the query carries <c>TenantId</c>.</strong> The
/// caller is identified by the JWT <c>tenant_id</c> claim; the
/// handler MUST filter on this tenant id so a caller from tenant A
/// cannot see cases from tenant B. This is the Phase-1 stand-in for
/// the (currently aspirational) <c>CallerHasCaseVisibility</c>
/// helper documented in the architecture audit.
/// </para>
/// </remarks>
public sealed record GetIncidentByIdQuery(
    Guid IncidentId,
    Guid TenantId) : IRequest<IncidentDetailDto?>;