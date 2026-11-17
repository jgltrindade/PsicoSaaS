namespace PsicoSaaS.Infrastructure.Common;

/// <summary>
/// Datas de negócio no fuso America/Sao_Paulo (vencimentos, "hoje" do financeiro). O servidor
/// pode estar em qualquer fuso; a regra de vencimento segue o calendário de quem usa o sistema.
/// </summary>
public static class BusinessCalendar
{
    public static readonly TimeZoneInfo SaoPaulo = TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo");

    public static DateOnly Today(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(timeProvider.GetUtcNow(), SaoPaulo).DateTime);
    }

    public static DateOnly ToLocalDate(DateTime utc) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), SaoPaulo));
}
