using PsicoSaaS.Domain.Entities;
using PsicoSaaS.Domain.Exceptions;

namespace PsicoSaaS.Tests.Unit;

public sealed class ChargeTests
{
    private static readonly DateTime Now = new(2026, 11, 16, 15, 0, 0, DateTimeKind.Utc);
    private static readonly DateOnly Today = new(2026, 11, 16);

    private static Charge NewCharge(decimal amount = 250m, DateOnly? due = null) =>
        new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), amount, due ?? Today, "Consulta", Guid.NewGuid(), Now);

    [Fact]
    public void Partial_then_full_payment_updates_balance_and_status()
    {
        var charge = NewCharge();

        charge.RegisterPayment(100m, PaymentMethod.Pix, Today, null, Guid.NewGuid(), Now);
        Assert.Equal(ChargeStatus.PartiallyPaid, charge.Status);
        Assert.Equal(150m, charge.Balance);

        charge.RegisterPayment(150m, PaymentMethod.Cash, Today, "restante", Guid.NewGuid(), Now);
        Assert.Equal(ChargeStatus.Paid, charge.Status);
        Assert.Equal(0m, charge.Balance);
        Assert.Equal(2, charge.Payments.Count);
    }

    [Fact]
    public void Payment_cannot_exceed_balance_or_be_zero()
    {
        var charge = NewCharge(200m);
        charge.RegisterPayment(150m, PaymentMethod.Pix, Today, null, Guid.NewGuid(), Now);

        var exceeds = Assert.Throws<BusinessRuleException>(() => charge.RegisterPayment(50.01m, PaymentMethod.Pix, Today, null, Guid.NewGuid(), Now));
        Assert.Contains("R$ 50,00", exceeds.Message, StringComparison.Ordinal);
        Assert.Throws<BusinessRuleException>(() => charge.RegisterPayment(0m, PaymentMethod.Pix, Today, null, Guid.NewGuid(), Now));
        Assert.Equal(150m, charge.PaidAmount);
    }

    [Fact]
    public void Paid_charge_does_not_accept_new_payments()
    {
        var charge = NewCharge(100m);
        charge.RegisterPayment(100m, PaymentMethod.Pix, Today, null, Guid.NewGuid(), Now);

        Assert.Throws<BusinessRuleException>(() => charge.RegisterPayment(1m, PaymentMethod.Pix, Today, null, Guid.NewGuid(), Now));
    }

    [Fact]
    public void Open_charge_past_due_is_overdue_but_paid_or_cancelled_is_not()
    {
        var overdue = NewCharge(due: Today.AddDays(-1));
        Assert.Equal(ChargeStatus.Overdue, overdue.EffectiveStatus(Today));
        Assert.Equal(ChargeStatus.Pending, NewCharge(due: Today).EffectiveStatus(Today));

        overdue.RegisterPayment(10m, PaymentMethod.Pix, Today, null, Guid.NewGuid(), Now);
        Assert.Equal(ChargeStatus.Overdue, overdue.EffectiveStatus(Today));

        var paid = NewCharge(100m, Today.AddDays(-5));
        paid.RegisterPayment(100m, PaymentMethod.Pix, Today, null, Guid.NewGuid(), Now);
        Assert.Equal(ChargeStatus.Paid, paid.EffectiveStatus(Today));

        var cancelled = NewCharge(due: Today.AddDays(-5));
        cancelled.Cancel("Lançada por engano", Now);
        Assert.Equal(ChargeStatus.Cancelled, cancelled.EffectiveStatus(Today));
        Assert.Equal(0m, cancelled.Balance);
    }

    [Fact]
    public void Cancel_requires_no_payments_and_refund_requires_payments()
    {
        var pending = NewCharge();
        Assert.Throws<BusinessRuleException>(() => pending.Refund("sem pagamento", Now));

        var withPayment = NewCharge();
        withPayment.RegisterPayment(50m, PaymentMethod.Pix, Today, null, Guid.NewGuid(), Now);
        Assert.Throws<BusinessRuleException>(() => withPayment.Cancel("tem pagamento", Now));

        withPayment.Refund("Paciente desistiu do pacote", Now);
        Assert.Equal(ChargeStatus.Refunded, withPayment.Status);
        Assert.Equal(0m, withPayment.Balance);
        Assert.Equal("Paciente desistiu do pacote", withPayment.StatusReason);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-10)]
    [InlineData(100000.01)]
    public void Charge_amount_must_be_positive_and_within_limit(double amount)
    {
        Assert.Throws<BusinessRuleException>(() => NewCharge((decimal)amount));
    }
}
