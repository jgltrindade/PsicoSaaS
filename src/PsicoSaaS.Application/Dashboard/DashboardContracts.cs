using PsicoSaaS.Application.Appointments;
using PsicoSaaS.Application.Finance;
using PsicoSaaS.Domain.Entities;
using PsicoSaaS.Domain.Enums;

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
/// <param name="PatientsWithoutReturn">Pacientes ativos visíveis sem consulta futura agendada ou confirmada.</param>
/// <param name="Attention">Pacientes que pedem uma ação (rascunho, falta sem remarcação, 30 dias sem consulta).</param>
public sealed record DashboardSummaryDto(
    DateOnly Today,
    IReadOnlyList<AppointmentDto> TodayAppointments,
    int UpcomingAppointments,
    int? ActivePatients,
    int? PendingClinicalDrafts,
    FinanceSummaryDto? Finance,
    int? PatientsWithoutReturn = null,
    IReadOnlyList<DashboardAttentionItemDto>? Attention = null);

/// <summary>Motivos de <see cref="DashboardAttentionItemDto"/>.</summary>
public static class DashboardAttentionReasons
{
    /// <summary>Registro clínico do próprio psicólogo ainda em rascunho (só para o autor).</summary>
    public const string Draft = "draft";

    /// <summary>Falta nos últimos 30 dias, sem consulta futura.</summary>
    public const string NoShow = "no-show";

    /// <summary>Já foi atendido, mas está há 30 dias ou mais sem consulta e sem nada agendado.</summary>
    public const string Inactive = "inactive";
}

/// <param name="ReferenceUtc">Consulta do rascunho ou da falta; última consulta realizada para "inactive".</param>
/// <param name="AppointmentId">Consulta do rascunho ou da falta, quando houver.</param>
public sealed record DashboardAttentionItemDto(
    Guid PatientId,
    string PatientName,
    string Reason,
    DateTime? ReferenceUtc,
    Guid? AppointmentId);

/// <summary>Consultas por dia, para a faixa de seleção de data.</summary>
/// <param name="ActiveAppointments">Consultas não canceladas do dia.</param>
public sealed record DashboardDayCountDto(DateOnly Date, int ActiveAppointments);

/// <summary>
/// Consulta do dia com informações para o card. <paramref name="RecordStatus"/> só é preenchido
/// para quem tem acesso clínico à consulta (o psicólogo dela); nunca há conteúdo clínico.
/// </summary>
/// <param name="IsFirstSession">Nenhuma consulta realizada antes com o mesmo profissional.</param>
/// <param name="PatientHasUpcoming">O paciente tem consulta futura agendada ou confirmada.</param>
public sealed record DashboardAppointmentDto(
    AppointmentDto Appointment,
    ClinicalRecordStatus? RecordStatus,
    bool IsFirstSession,
    bool PatientHasUpcoming);

/// <summary>Resumo do prontuário do próximo atendimento (somente contagens e datas).</summary>
public sealed record DashboardClinicalSummaryDto(
    DateTime? LastRecordAtUtc,
    ClinicalRecordStatus? LastRecordStatus,
    int RecordCount,
    int AudioCount);

/// <summary>Próximo atendimento do dia, em destaque.</summary>
/// <param name="SessionNumber">Consultas realizadas com o mesmo profissional antes desta, mais um.</param>
/// <param name="Clinical">Somente para quem tem acesso clínico à consulta.</param>
public sealed record DashboardNextAppointmentDto(
    Guid AppointmentId,
    DateOnly? PatientBirthDate,
    string PatientPhone,
    DateTime PatientSinceUtc,
    int SessionNumber,
    DashboardClinicalSummaryDto? Clinical);

/// <summary>Um dia da agenda na página inicial: faixa da semana, consultas do dia e o próximo atendimento.</summary>
public sealed record DashboardDayDto(
    DateOnly Date,
    DateOnly WeekStart,
    IReadOnlyList<DashboardDayCountDto> Week,
    IReadOnlyList<DashboardAppointmentDto> Appointments,
    DashboardNextAppointmentDto? Next);

public interface IDashboardService
{
    Task<DashboardSummaryDto> GetSummaryAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Agenda de um dia (padrão: hoje) e a faixa de 7 dias a partir de <paramref name="weekStart"/>
    /// (padrão: o dia pedido). Datas a mais de um ano de hoje são recusadas.
    /// </summary>
    Task<DashboardDayDto> GetDayAsync(DateOnly? day, DateOnly? weekStart, CancellationToken cancellationToken);
}
