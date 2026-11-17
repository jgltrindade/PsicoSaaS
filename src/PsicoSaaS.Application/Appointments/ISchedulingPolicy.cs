namespace PsicoSaaS.Application.Appointments;

/// <summary>
/// Política de agenda definida no servidor (especificação §4.3): por padrão, consultas ativas do mesmo
/// profissional não podem se sobrepor; a sobreposição só é aceita quando explicitamente habilitada.
/// </summary>
public interface ISchedulingPolicy
{
    bool AllowOverlappingAppointments { get; }
}
