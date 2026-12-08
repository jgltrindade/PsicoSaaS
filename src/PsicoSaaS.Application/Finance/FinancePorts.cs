using PsicoSaaS.Application.Common;
using PsicoSaaS.Domain.Entities;
using PsicoSaaS.Domain.Enums;

namespace PsicoSaaS.Application.Finance;

/// <summary>Dados mínimos da consulta para gerar uma cobrança.</summary>
public sealed record AppointmentForBilling(Guid Id, Guid PatientId, DateTime StartsAtUtc, AppointmentStatus Status, decimal Price);

/// <summary>Escrita de cobranças da organização ativa (cobrança de outra organização = inexistente).</summary>
public interface IChargeRepository
{
    Task<Charge?> FindAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Há cobrança que conta para a consulta (qualquer situação exceto cancelada).</summary>
    Task<bool> HasActiveChargeAsync(Guid appointmentId, CancellationToken cancellationToken);

    void Add(Charge charge);

    void AddPayment(Payment payment);
}

/// <summary>Leituras do financeiro já projetadas (situação "Vencida" derivada de <c>today</c>).</summary>
public interface IFinanceQueries
{
    Task<AppointmentForBilling?> FindAppointmentAsync(Guid appointmentId, CancellationToken cancellationToken);

    Task<PagedResult<ChargeDto>> ListChargesAsync(ChargeListQuery query, DateOnly today, CancellationToken cancellationToken);

    Task<ChargeDto?> GetChargeAsync(Guid id, DateOnly today, CancellationToken cancellationToken);

    Task<FinanceSummaryDto> GetSummaryAsync(DateOnly periodStart, DateOnly periodEnd, DateOnly today, CancellationToken cancellationToken);

    /// <summary>Um item por mês, de <paramref name="firstMonth"/> (dia 1) em diante, inclusive meses sem movimento.</summary>
    Task<IReadOnlyList<MonthlyTotalsDto>> GetMonthlyTotalsAsync(DateOnly firstMonth, int months, CancellationToken cancellationToken);

    Task<PagedResult<PaymentListItemDto>> ListPaymentsAsync(PaymentListQuery query, DateOnly periodStart, DateOnly periodEnd, DateOnly today, CancellationToken cancellationToken);

    /// <summary>Consultas (entre as informadas) que já têm cobrança ativa.</summary>
    Task<IReadOnlyList<Guid>> ChargedAppointmentIdsAsync(IReadOnlyCollection<Guid> appointmentIds, CancellationToken cancellationToken);
}
