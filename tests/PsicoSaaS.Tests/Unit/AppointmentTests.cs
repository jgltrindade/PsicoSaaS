using PsicoSaaS.Domain.Entities;
using PsicoSaaS.Domain.Enums;
using PsicoSaaS.Domain.Exceptions;

namespace PsicoSaaS.Tests.Unit;

public sealed class AppointmentTests
{
    private static readonly DateTime Now = new(2026, 11, 16, 15, 0, 0, DateTimeKind.Utc);

    private static Appointment Create(DateTime startsAtUtc, int duration = 50) =>
        new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            new AppointmentSchedule(Guid.NewGuid(), startsAtUtc, duration, AppointmentModality.InPerson, 199.999m, "  "), Now);

    [Fact]
    public void New_appointment_is_scheduled_with_end_time_and_rounded_price()
    {
        var appointment = Create(Now.AddDays(1));

        Assert.Equal(AppointmentStatus.Scheduled, appointment.Status);
        Assert.Equal(appointment.StartsAtUtc.AddMinutes(50), appointment.EndsAtUtc);
        Assert.Equal(200.00m, appointment.Price);
        Assert.Null(appointment.AdministrativeNotes);
        Assert.True(appointment.IsOpen);
    }

    [Theory]
    [InlineData(10)]
    [InlineData(241)]
    public void Duration_outside_limits_is_rejected(int duration)
    {
        Assert.Throws<BusinessRuleException>(() => Create(Now.AddDays(1), duration));
    }

    [Fact]
    public void Confirm_then_cancel_keeps_reason_and_closes_appointment()
    {
        var appointment = Create(Now.AddDays(1));

        appointment.Confirm(Now);
        appointment.Cancel("  Paciente pediu remarcação  ", Now);

        Assert.Equal(AppointmentStatus.Cancelled, appointment.Status);
        Assert.Equal("Paciente pediu remarcação", appointment.CancellationReason);
        Assert.False(appointment.IsOpen);
        Assert.Throws<BusinessRuleException>(() => appointment.Confirm(Now));
        Assert.Throws<BusinessRuleException>(() => appointment.Reschedule(
            new AppointmentSchedule(appointment.ProfessionalUserId, Now.AddDays(2), 50, AppointmentModality.Online, 100m, null), Now));
    }

    [Fact]
    public void Complete_and_no_show_require_the_appointment_to_have_started()
    {
        var future = Create(Now.AddHours(1));
        Assert.Throws<BusinessRuleException>(() => future.Complete(Now));
        Assert.Throws<BusinessRuleException>(() => future.MarkNoShow(Now));

        var past = Create(Now.AddHours(-1));
        past.Complete(Now);
        Assert.Equal(AppointmentStatus.Completed, past.Status);
        Assert.Throws<BusinessRuleException>(() => past.Cancel("tarde demais", Now));
    }

    [Fact]
    public void Completed_occupies_the_schedule_but_cancelled_and_no_show_do_not()
    {
        Assert.Contains(AppointmentStatus.Completed, Appointment.BlockingStatuses);
        Assert.DoesNotContain(AppointmentStatus.Cancelled, Appointment.BlockingStatuses);
        Assert.DoesNotContain(AppointmentStatus.NoShow, Appointment.BlockingStatuses);
    }
}
