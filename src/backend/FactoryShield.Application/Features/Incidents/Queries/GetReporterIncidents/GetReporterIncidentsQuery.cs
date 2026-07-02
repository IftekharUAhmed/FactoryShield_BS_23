using MediatR;

namespace FactoryShield.Application.Features.Incidents.Queries.GetReporterIncidents;

/// <summary>
/// Read-side query that returns the page of cases the calling
/// reporter has submitted, for the Reporter Dashboard
/// (<c>GET /v1/me/incidents</c>). Strictly caller-scoped — the
/// <see cref="ReporterId"/> field MUST come from the JWT <c>sub</c>
/// claim; a query-parameter override is explicitly NOT supported.
/// </summary>
/// <remarks>
/// <para>
/// <strong>Why the reporter id is part of the query record.</strong>
/// The Application-layer query is a plain POCO carrying the
/// caller-derived identity so the handler can hand it to the
/// repository's caller-scoped read method. Keeping the id on the
/// query (rather than pulling it from <c>IHttpContextAccessor</c>
/// inside the handler) preserves the Clean Architecture rule that
/// Application depends only on MediatR + abstractions.
/// </para>
/// <para>
/// <strong>Why no tenant id on the query.</strong> The Reporter
/// Dashboard is per-reporter; the reporter's tenant is implicit from
/// the JWT and not used as a cross-tenant visibility gate. The
/// <see cref="ICaseRepository.GetListByReporterIdAsync"/> contract
/// explicitly does not require a tenant id — the reporter is the
/// strict scoping key.
/// </para>
/// <para>
/// <strong>Page cap.</strong> The handler clamps <see cref="PageSize"/>
/// to the spec ceiling (200) so a misbehaving client cannot pull a
/// million-row page in one shot.
/// </para>
/// </remarks>
public sealed record GetReporterIncidentsQuery(
    Guid ReporterId,
    IReadOnlyList<Domain.Enums.CaseState>? States,
    int Page,
    int PageSize) : IRequest<ReporterIncidentsDto>;