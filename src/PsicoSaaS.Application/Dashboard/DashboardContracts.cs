using PsicoSaaS.Application.Appointments;
using PsicoSaaS.Application.Finance;

namespace PsicoSaaS.Application.Dashboard;

/// <summary>
/// Resumo da página inicial, recortado pelos papéis do usuário na organização ativa.
/// Blocos que o papel não pode ver vêm <c>null</c> (não são calculados).
/// </summary>
/// <param name="Today">Data de hoje no fuso America/Sao_Paulo.</param>
/// <param name="TodayAppointments">Consultas de hoje visíveis ao usuário (psicólogo: só as próprias).</param>
/// <param name="UpcomingAppointments">Consultas ativas dos próximos 7 dias (a partir de amanhã).</param>
/// <param name="ActivePatients">Pacientes ativos visíveis; <c>null</c> para quem não vê pacientes.</param>
/// <param name="PendingClinicalDrafts">Rascunhos de prontuário do próprio psicólogo; <c>null</c> para outros papéis.</param>
/// <param name="Finance">Resumo financeiro do mês; <c>null</c> sem papel financeiro.</param>
public sealed record DashboardSummaryDto(
    DateOnly Today,
    IReadOnlyList<AppointmentDto> TodayAppointments,
    int UpcomingAppointments,
    int? ActivePatients,
    int? PendingClinicalDrafts,
    FinanceSummaryDto? Finance);

public interface IDashboardService
{
    Task<DashboardSummaryDto> GetSummaryAsync(CancellationToken cancellationToken);
}
