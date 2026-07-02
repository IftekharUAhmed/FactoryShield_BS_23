using MediatR;

namespace FactoryShield.Application.Features.Resolutions.Queries.GetAssignedIncidents;

/// <summary>
/// Read-side query that returns the page of cases where the calling
/// Resolver is the named owner of at least one CAPA — the Resolver
/// Dashboard (<c>GET /v1/resolvers/me/incidents</c>).
/// </summary>
/// <remarks>
/// <para>
/// <strong>Why the resolver id is on the query.</strong> The
/// resolver-of-record signal lives in
/// <c>corrective_action.assigned_owner_user_id</c> (Monitoring &amp;
/// Governance §2.4 / §4.5). The handler forwards the JWT-derived
/// <see cref="ResolverId"/> to the repository's caller-scoped read
/// method. The repository joins through the CAPA table to find the
/// set of cases the caller owns.
/// </para>
/// <para>
/// <strong>Tenant gate.</strong> The query carries an explicit
/// <see cref="TenantId"/>; the repository enforces a tenant filter
/// so a caller from tenant A cannot see cases from tenant B even if
/// a CAPA owner id happens to collide across tenants.
/// </para>
/// <para>
/// <strong>Page cap.</strong> The handler clamps <see cref="PageSize"/>
/// to the spec ceiling (200) so a misbehaving client cannot pull a
/// million-row page in one shot.
/// </para>
/// </remarks>
public sealed record GetAssignedIncidentsQuery(
    Guid TenantId,
    Guid ResolverId,
    IReadOnlyList<Domain.Enums.CaseState>? States,
    int Page,
    int PageSize) : IRequest<AssignedIncidentsDto>;