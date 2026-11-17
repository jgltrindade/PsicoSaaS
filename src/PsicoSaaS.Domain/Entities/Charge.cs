using System.Globalization;
using PsicoSaaS.Domain.Common;
using PsicoSaaS.Domain.Exceptions;

namespace PsicoSaaS.Domain.Entities;

/// <summary>
/// Situação persistida da cobrança. "Vencida" (Overdue) não é gravada: é derivada na leitura
/// (saldo em aberto e vencimento anterior à data atual), para nunca ficar desatualizada.
/// </summary>
public enum ChargeStatus
{
    Pending = 1,
    PartiallyPaid = 2,
    Paid = 3,
    Overdue = 4,
    Cancelled = 5,
    Refunded = 6,
}

public enum PaymentMethod
{
    Pix = 1,
    Cash = 2,
    CreditCard = 3,
    DebitCard = 4,
    BankTransfer = 5,
    Other = 6,
}

/// <summary>
/// Cobrança de uma consulta. O pagamento é sempre um lançamento manual: o sistema não confirma
/// transações bancárias. <see cref="PaidAmount"/> é mantido junto com os pagamentos e funciona como
/// token de concorrência (dois lançamentos simultâneos não ultrapassam o saldo).
/// </summary>
public class Charge : ITenantOwned
{
    public const decimal MaxAmount = 100_000m;
    public const int DescriptionMaxLength = 300;
    public const int ReasonMaxLength = 500;

    public const string CancelledWithAppointmentReason = "Cancelada automaticamente: a consulta foi cancelada.";
    public const string CancelledZeroPriceReason = "Cancelada automaticamente: o valor da consulta passou a ser zero.";

    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    private readonly List<Payment> _payments = [];

    private Charge()
    {
        Description = string.Empty;
    }

    public Charge(Guid organizationId, Guid appointmentId, Guid patientId, decimal amount, DateOnly dueDate, string description, Guid createdByUserId, DateTime nowUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(description);
        EnsureValidAmount(amount);

        Id = Guid.CreateVersion7();
        OrganizationId = organizationId;
        AppointmentId = appointmentId;
        PatientId = patientId;
        Amount = decimal.Round(amount, 2);
        DueDate = dueDate;
        Description = description.Trim();
        Status = ChargeStatus.Pending;
        CreatedByUserId = createdByUserId;
        CreatedAtUtc = nowUtc;
        UpdatedAtUtc = nowUtc;
    }

    public Guid Id { get; private set; }

    public Guid OrganizationId { get; private set; }

    public Guid AppointmentId { get; private set; }

    public Guid PatientId { get; private set; }

    public decimal Amount { get; private set; }

    public decimal PaidAmount { get; private set; }

    public DateOnly DueDate { get; private set; }

    /// <summary>Descrição administrativa (ex.: "Sessão de 17/11"). Nunca conteúdo clínico.</summary>
    public string Description { get; private set; }

    /// <summary>Pending, PartiallyPaid, Paid, Cancelled ou Refunded (Overdue é derivado).</summary>
    public ChargeStatus Status { get; private set; }

    public string? StatusReason { get; private set; }

    public Guid CreatedByUserId { get; private set; }

    public DateTime CreatedAtUtc { get; private set; }

    public DateTime UpdatedAtUtc { get; private set; }

    public IReadOnlyCollection<Payment> Payments => _payments.AsReadOnly();

    public decimal Balance => IsClosed ? 0 : Amount - PaidAmount;

    /// <summary>Já recebeu dinheiro e não foi estornada: alterações na consulta exigem ação do financeiro.</summary>
    public bool HasActivePayments => Status is ChargeStatus.PartiallyPaid or ChargeStatus.Paid;

    /// <summary>Descrição padrão gerada a partir da data da sessão (calendário local).</summary>
    public static string DefaultDescription(DateOnly appointmentDate) =>
        $"Consulta de {appointmentDate.ToString("dd/MM/yyyy", PtBr)}";

    /// <summary>Aceita novos pagamentos (pendente ou parcialmente paga).</summary>
    public bool IsOpen => Status is ChargeStatus.Pending or ChargeStatus.PartiallyPaid;

    private bool IsClosed => Status is ChargeStatus.Cancelled or ChargeStatus.Refunded;

    /// <summary>Situação efetiva: Overdue quando em aberto e vencida em relação a <paramref name="today"/>.</summary>
    public ChargeStatus EffectiveStatus(DateOnly today) => EffectiveStatus(Status, DueDate, today);

    public static ChargeStatus EffectiveStatus(ChargeStatus stored, DateOnly dueDate, DateOnly today) =>
        stored is ChargeStatus.Pending or ChargeStatus.PartiallyPaid && dueDate < today ? ChargeStatus.Overdue : stored;

    public Payment RegisterPayment(decimal amount, PaymentMethod method, DateOnly paidOn, string? notes, Guid recordedByUserId, DateTime nowUtc)
    {
        if (!IsOpen)
        {
            throw new BusinessRuleException("charge.closed", "Esta cobrança não aceita novos pagamentos.");
        }

        amount = decimal.Round(amount, 2);
        if (amount <= 0)
        {
            throw new BusinessRuleException("payment.amount", "Informe um valor de pagamento maior que zero.");
        }

        if (amount > Balance)
        {
            throw new BusinessRuleException("payment.exceeds-balance", $"O pagamento excede o saldo em aberto (R$ {Balance.ToString("N2", CultureInfo.GetCultureInfo("pt-BR"))}).");
        }

        var payment = new Payment(OrganizationId, Id, amount, method, paidOn, notes, recordedByUserId, nowUtc);
        _payments.Add(payment);
        PaidAmount += amount;
        Status = PaidAmount >= Amount ? ChargeStatus.Paid : ChargeStatus.PartiallyPaid;
        UpdatedAtUtc = nowUtc;
        return payment;
    }

    /// <summary>Cancela cobrança sem pagamentos. Com pagamentos, o caminho é o estorno.</summary>
    public void Cancel(string reason, DateTime nowUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        if (Status != ChargeStatus.Pending || PaidAmount > 0)
        {
            throw new BusinessRuleException("charge.cancel", "Só é possível cancelar cobranças sem pagamentos. Para cobranças pagas, registre o estorno.");
        }

        Status = ChargeStatus.Cancelled;
        StatusReason = reason.Trim();
        UpdatedAtUtc = nowUtc;
    }

    /// <summary>
    /// Acompanha a remarcação da consulta enquanto a cobrança está pendente e sem pagamentos:
    /// o valor segue o novo preço só se ainda era o preço anterior (valores ajustados à mão são
    /// mantidos) e o vencimento segue a nova data só se ainda era a data anterior da sessão.
    /// Preço zero cancela a cobrança. Com pagamentos, nada muda aqui (a consulta recusa a troca de preço).
    /// </summary>
    public ChargeAdjustment FollowAppointmentChange(decimal oldPrice, decimal newPrice, DateOnly oldDate, DateOnly newDate, DateTime nowUtc)
    {
        if (Status != ChargeStatus.Pending || PaidAmount > 0)
        {
            return ChargeAdjustment.None;
        }

        var amountChanged = false;
        if (newPrice != oldPrice && Amount == decimal.Round(oldPrice, 2))
        {
            if (newPrice <= 0)
            {
                Cancel(CancelledZeroPriceReason, nowUtc);
                return new ChargeAdjustment(AmountChanged: false, DueDateChanged: false, Cancelled: true);
            }

            EnsureValidAmount(newPrice);
            Amount = decimal.Round(newPrice, 2);
            amountChanged = true;
        }

        var dueDateChanged = false;
        if (newDate != oldDate && DueDate == oldDate)
        {
            DueDate = newDate;
            dueDateChanged = true;
            if (Description == DefaultDescription(oldDate))
            {
                Description = DefaultDescription(newDate);
            }
        }

        if (amountChanged || dueDateChanged)
        {
            UpdatedAtUtc = nowUtc;
        }

        return new ChargeAdjustment(amountChanged, dueDateChanged, Cancelled: false);
    }

    /// <summary>Estorno simulado (registro manual): a cobrança deixa de contar como recebida.</summary>
    public void Refund(string reason, DateTime nowUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        if (Status is not (ChargeStatus.Paid or ChargeStatus.PartiallyPaid))
        {
            throw new BusinessRuleException("charge.refund", "Só é possível estornar cobranças com pagamentos.");
        }

        Status = ChargeStatus.Refunded;
        StatusReason = reason.Trim();
        UpdatedAtUtc = nowUtc;
    }

    private static void EnsureValidAmount(decimal amount)
    {
        if (amount is <= 0 or > MaxAmount)
        {
            throw new BusinessRuleException("charge.amount", "Informe um valor entre R$ 0,01 e R$ 100.000,00.");
        }
    }
}

/// <summary>O que mudou na cobrança ao acompanhar a consulta (para auditoria).</summary>
public sealed record ChargeAdjustment(bool AmountChanged, bool DueDateChanged, bool Cancelled)
{
    public static ChargeAdjustment None { get; } = new(false, false, false);

    public bool HasChanges => AmountChanged || DueDateChanged || Cancelled;
}

/// <summary>Pagamento lançado manualmente por usuário autorizado.</summary>
public class Payment : ITenantOwned
{
    public const int NotesMaxLength = 300;

    private Payment()
    {
    }

    internal Payment(Guid organizationId, Guid chargeId, decimal amount, PaymentMethod method, DateOnly paidOn, string? notes, Guid recordedByUserId, DateTime nowUtc)
    {
        Id = Guid.CreateVersion7();
        OrganizationId = organizationId;
        ChargeId = chargeId;
        Amount = amount;
        Method = method;
        PaidOn = paidOn;
        Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        RecordedByUserId = recordedByUserId;
        CreatedAtUtc = nowUtc;
    }

    public Guid Id { get; private set; }

    public Guid OrganizationId { get; private set; }

    public Guid ChargeId { get; private set; }

    public decimal Amount { get; private set; }

    public PaymentMethod Method { get; private set; }

    /// <summary>Data do pagamento informada pelo usuário (calendário local).</summary>
    public DateOnly PaidOn { get; private set; }

    public string? Notes { get; private set; }

    public Guid RecordedByUserId { get; private set; }

    public DateTime CreatedAtUtc { get; private set; }
}
