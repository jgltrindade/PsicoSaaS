using System.ComponentModel.DataAnnotations;
using PsicoSaaS.Application.Appointments;
using PsicoSaaS.Application.Common;
using PsicoSaaS.Domain.Entities;

namespace PsicoSaaS.Application.Finance;

public sealed class ChargeListQuery
{
    /// <summary>Inclui Overdue (derivado: em aberto e vencida).</summary>
    public ChargeStatus? Status { get; init; }

    public Guid? PatientId { get; init; }

    public Guid? AppointmentId { get; init; }

    public DateOnly? DueFrom { get; init; }

    public DateOnly? DueTo { get; init; }

    /// <summary>Somente cobranças com saldo (pendentes e parcialmente pagas, vencidas ou não).</summary>
    public bool? Open { get; init; }

    /// <summary>Psicólogo da consulta cobrada.</summary>
    public Guid? ProfessionalUserId { get; init; }

    /// <summary>Trecho do nome do paciente.</summary>
    [StringLength(ChargeListLimits.SearchMaxLength, ErrorMessage = "A busca deve ter no máximo {1} caracteres.")]
    public string? Search { get; init; }

    /// <summary>Padrão: vencimento mais recente primeiro.</summary>
    public ChargeSort? Sort { get; init; }

    public int? Page { get; init; }

    public int? PageSize { get; init; }
}

public enum ChargeSort
{
    DueDateDesc,
    DueDateAsc,
}

public static class ChargeListLimits
{
    public const int SearchMaxLength = 100;
}

/// <summary>Pagamentos lançados no período (padrão: mês atual), mais recentes primeiro. Estornados ficam de fora.</summary>
public sealed class PaymentListQuery
{
    public DateOnly? From { get; init; }

    public DateOnly? To { get; init; }

    public Guid? ProfessionalUserId { get; init; }

    [StringLength(ChargeListLimits.SearchMaxLength, ErrorMessage = "A busca deve ter no máximo {1} caracteres.")]
    public string? Search { get; init; }

    public int? Page { get; init; }

    public int? PageSize { get; init; }
}

public sealed class CreateChargeRequest
{
    [Required(ErrorMessage = "Informe a consulta.")]
    public Guid? AppointmentId { get; init; }

    /// <summary>Padrão: valor da consulta.</summary>
    [Range(typeof(decimal), "0.01", "100000", ParseLimitsInInvariantCulture = true, ConvertValueInInvariantCulture = true, ErrorMessage = "Informe um valor entre R$ 0,01 e R$ 100.000,00.")]
    public decimal? Amount { get; init; }

    /// <summary>Padrão: data da consulta (horário de Brasília).</summary>
    public DateOnly? DueDate { get; init; }

    [StringLength(Charge.DescriptionMaxLength, ErrorMessage = "A descrição deve ter no máximo {1} caracteres.")]
    public string? Description { get; init; }
}

public sealed class RegisterPaymentRequest
{
    [Required(ErrorMessage = "Informe o valor.")]
    [Range(typeof(decimal), "0.01", "100000", ParseLimitsInInvariantCulture = true, ConvertValueInInvariantCulture = true, ErrorMessage = "Informe um valor entre R$ 0,01 e R$ 100.000,00.")]
    public decimal? Amount { get; init; }

    [Required(ErrorMessage = "Informe a forma de pagamento.")]
    public PaymentMethod? Method { get; init; }

    /// <summary>Padrão: hoje (horário de Brasília). Não pode ser futura.</summary>
    public DateOnly? PaidOn { get; init; }

    [StringLength(Payment.NotesMaxLength, ErrorMessage = "As observações devem ter no máximo {1} caracteres.")]
    public string? Notes { get; init; }
}

public sealed class ChargeReasonRequest
{
    [Required(ErrorMessage = "Informe o motivo.")]
    [StringLength(Charge.ReasonMaxLength, MinimumLength = 3, ErrorMessage = "O motivo deve ter entre {2} e {1} caracteres.")]
    public string Reason { get; init; } = string.Empty;
}

public sealed record PaymentDto(Guid Id, decimal Amount, PaymentMethod Method, DateOnly PaidOn, string? Notes, string RecordedByName, DateTime CreatedAtUtc);

public sealed record ChargeDto(
    Guid Id,
    Guid AppointmentId,
    DateTime AppointmentStartsAtUtc,
    Guid PatientId,
    string PatientName,
    string PatientPhone,
    string ProfessionalName,
    decimal Amount,
    decimal PaidAmount,
    decimal Balance,
    DateOnly DueDate,
    string Description,
    ChargeStatus Status,
    string? StatusReason,
    DateTime CreatedAtUtc,
    IReadOnlyList<PaymentDto> Payments);

public sealed record PaymentMethodTotalDto(PaymentMethod Method, decimal Amount);

public sealed record AgingBucketDto(decimal Balance, int Charges);

/// <summary>Saldo em aberto hoje por atraso: a vencer, 1–7, 8–30 e mais de 30 dias após o vencimento.</summary>
public sealed record OpenBalanceAgingDto(AgingBucketDto NotDue, AgingBucketDto Late1To7, AgingBucketDto Late8To30, AgingBucketDto Late31Plus);

/// <summary>
/// Resumo do período (datas de calendário em Brasília). Recebido e faturado são do período; saldo em aberto,
/// vencido, pacientes com saldo e faixas de atraso são a situação de hoje.
/// </summary>
public sealed record FinanceSummaryDto(
    DateOnly From,
    DateOnly To,
    decimal ReceivedInPeriod,
    decimal BilledInPeriod,
    decimal OpenBalance,
    decimal OverdueBalance,
    int OpenCharges,
    int OverdueCharges,
    IReadOnlyList<PaymentMethodTotalDto> ReceivedByMethod,
    int OpenPatients,
    OpenBalanceAgingDto Aging);

/// <summary>Totais de um mês: recebido (pagamentos lançados, sem estornados) e faturado (vencimentos, sem canceladas).</summary>
public sealed record MonthlyTotalsDto(DateOnly Month, decimal Received, decimal Billed);

public sealed record PaymentListItemDto(
    Guid Id,
    Guid ChargeId,
    Guid PatientId,
    string PatientName,
    string ProfessionalName,
    decimal Amount,
    PaymentMethod Method,
    DateOnly PaidOn,
    ChargeStatus ChargeStatus,
    decimal ChargeBalance);

public interface IFinanceService
{
    Task<PagedResult<ChargeDto>> ListChargesAsync(ChargeListQuery query, CancellationToken cancellationToken);

    Task<ChargeDto> GetChargeAsync(Guid id, CancellationToken cancellationToken);

    Task<ChargeDto> CreateChargeAsync(CreateChargeRequest request, CancellationToken cancellationToken);

    Task<ChargeDto> RegisterPaymentAsync(Guid chargeId, RegisterPaymentRequest request, CancellationToken cancellationToken);

    Task<ChargeDto> CancelChargeAsync(Guid chargeId, string reason, CancellationToken cancellationToken);

    Task<ChargeDto> RefundChargeAsync(Guid chargeId, string reason, CancellationToken cancellationToken);

    Task<FinanceSummaryDto> GetSummaryAsync(DateOnly? startDate, DateOnly? endDate, CancellationToken cancellationToken);

    /// <summary>Recebido e faturado mês a mês, terminando no mês de <paramref name="until"/> (padrão: mês atual).</summary>
    Task<IReadOnlyList<MonthlyTotalsDto>> GetMonthlyTotalsAsync(DateOnly? until, int? months, CancellationToken cancellationToken);

    Task<PagedResult<PaymentListItemDto>> ListPaymentsAsync(PaymentListQuery query, CancellationToken cancellationToken);

    /// <summary>Consultas não canceladas, no período, ainda sem cobrança ativa.</summary>
    Task<IReadOnlyList<AppointmentDto>> ListBillableAppointmentsAsync(DateOnly startDate, DateOnly endDate, CancellationToken cancellationToken);
}
