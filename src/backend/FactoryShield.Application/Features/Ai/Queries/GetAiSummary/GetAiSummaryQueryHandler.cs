using FactoryShield.Application.Common.Abstractions.Persistence.Repositories;
using MediatR;

namespace FactoryShield.Application.Features.Ai.Queries.GetAiSummary;

/// <summary>
/// Handles <see cref="GetAiSummaryQuery"/> by delegating to the
/// tenant + case scoped read on
/// <see cref="ICaseRepository.GetAiSummaryAsync"/> and projecting the
/// row pair to the wire-shape <see cref="AiSummaryDto"/>.
/// </summary>
/// <remarks>
/// <para>
/// <strong>Read-only path.</strong> Uses
/// <see cref="ICaseRepository.GetAiSummaryAsync"/>, which is
/// implemented with <c>AsNoTracking()</c>.
/// </para>
/// <para>
/// <strong>Information-hiding.</strong> When the repository returns
/// <c>null</c> (case not found OR not visible to the caller's
/// tenant), the handler returns <c>null</c> to the controller so
/// the API layer can render a stable <c>404 Not Found</c> —
/// callers cannot distinguish "case not found" from "case not in
/// my tenant" (api-contracts §1.3.1).
/// </para>
/// <para>
/// <strong>Phase 1 stub.</strong> When the <c>ai_output</c> /
/// <c>ai_feedback</c> tables land via the §9.8 migration, the
/// repository method swaps to a real LINQ query and this handler
/// only needs to forward the fields onto the DTO.
/// </para>
/// </remarks>
public sealed class GetAiSummaryQueryHandler
    : IRequestHandler<GetAiSummaryQuery, AiSummaryDto?>
{
    private readonly ICaseRepository _caseRepository;

    /// <summary>
    /// Creates a new <see cref="GetAiSummaryQueryHandler"/> bound to
    /// the supplied case repository.
    /// </summary>
    public GetAiSummaryQueryHandler(ICaseRepository caseRepository)
    {
        _caseRepository = caseRepository ?? throw new ArgumentNullException(nameof(caseRepository));
    }

    /// <inheritdoc />
    public async Task<AiSummaryDto?> Handle(
        GetAiSummaryQuery request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var pair = await _caseRepository
            .GetAiSummaryAsync(request.TenantId, request.IncidentId, cancellationToken)
            .ConfigureAwait(false);

        if (pair is null)
        {
            // Information-hiding per api-contracts §1.3.1.
            return null;
        }

        // Phase 1: both rows are null until the ai_output / ai_feedback
        // tables land. Render the empty-state shape so the controller
        // can produce a stable 404 ("no AI summary available for this
        // case yet") rather than throwing.
        return new AiSummaryDto(
            IncidentId: request.IncidentId,
            TenantId: pair.TenantId,
            LatestAiOutput: pair.LatestAiOutput is null
                ? null
                : new AiOutputDto(
                    Id: pair.LatestAiOutput.Id,
                    CaseId: pair.LatestAiOutput.CaseId,
                    CapabilityName: pair.LatestAiOutput.CapabilityName,
                    PromptText: pair.LatestAiOutput.PromptText,
                    ResponseText: pair.LatestAiOutput.ResponseText,
                    ConfidenceLevel: pair.LatestAiOutput.ConfidenceLevel,
                    GovernanceSchemaVersion: pair.LatestAiOutput.GovernanceSchemaVersion,
                    GeneratedAt: pair.LatestAiOutput.GeneratedAt),
            LatestAiFeedback: pair.LatestAiFeedback is null
                ? null
                : new AiFeedbackDto(
                    Id: pair.LatestAiFeedback.Id,
                    AiOutputId: pair.LatestAiFeedback.AiOutputId,
                    ReviewerUserId: pair.LatestAiFeedback.ReviewerUserId,
                    Accepted: pair.LatestAiFeedback.Accepted,
                    Rationale: pair.LatestAiFeedback.Rationale,
                    SubmittedAt: pair.LatestAiFeedback.SubmittedAt));
    }
}