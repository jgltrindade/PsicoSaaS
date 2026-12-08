using PsicoSaaS.Application.Abstractions;
using PsicoSaaS.Application.Authorization;
using PsicoSaaS.Domain.Entities;
using PsicoSaaS.Domain.Enums;

namespace PsicoSaaS.Infrastructure.Appointments;

/// <summary>
/// Consultas que o usuário enxerga (a organização já vem do filtro global): papéis administrativos e
/// financeiro veem a agenda inteira; psicólogo, só as próprias. Usado pela agenda e pela lista de pacientes.
/// </summary>
internal static class AppointmentVisibility
{
    public static IQueryable<Appointment> VisibleTo(this IQueryable<Appointment> appointments, TenantInfo tenant)
    {
        if (AccessRules.CanViewAllAppointments(tenant))
        {
            return appointments;
        }

        if (tenant.IsInRole(OrganizationRole.Psychologist))
        {
            var userId = tenant.UserId;
            return appointments.Where(a => a.ProfessionalUserId == userId);
        }

        return appointments.Where(_ => false);
    }
}
