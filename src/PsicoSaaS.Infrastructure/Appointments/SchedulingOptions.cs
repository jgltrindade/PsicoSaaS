using Microsoft.Extensions.Options;
using PsicoSaaS.Application.Appointments;

namespace PsicoSaaS.Infrastructure.Appointments;

/// <summary>Seção <c>Scheduling</c> da configuração (variável de ambiente <c>Scheduling__AllowOverlappingAppointments</c>).</summary>
public sealed class SchedulingOptions
{
    public const string SectionName = "Scheduling";

    /// <summary>
    /// Aceita consultas ativas sobrepostas para o mesmo profissional (ex.: atendimentos em grupo).
    /// Desligado por padrão; vale para todas as organizações desta instalação.
    /// </summary>
    public bool AllowOverlappingAppointments { get; init; }
}

public sealed class OptionsSchedulingPolicy(IOptions<SchedulingOptions> options) : ISchedulingPolicy
{
    public bool AllowOverlappingAppointments => options.Value.AllowOverlappingAppointments;
}
