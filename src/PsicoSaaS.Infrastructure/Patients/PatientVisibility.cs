using PsicoSaaS.Application.Abstractions;
using PsicoSaaS.Application.Authorization;
using PsicoSaaS.Domain.Entities;
using PsicoSaaS.Domain.Enums;

namespace PsicoSaaS.Infrastructure.Patients;

/// <summary>
/// Segunda camada de escopo (a primeira é o filtro global de organização): papéis administrativos
/// veem todos os pacientes; psicólogo vê apenas os vinculados a ele. Usado por pacientes e agenda.
/// </summary>
internal static class PatientVisibility
{
    public static IQueryable<Patient> VisibleTo(this IQueryable<Patient> patients, TenantInfo tenant)
    {
        if (AccessRules.CanViewAllPatients(tenant))
        {
            return patients;
        }

        if (tenant.IsInRole(OrganizationRole.Psychologist))
        {
            var userId = tenant.UserId;
            return patients.Where(p => p.Assignments.Any(a => a.IsActive && a.ProfessionalUserId == userId));
        }

        return patients.Where(_ => false);
    }
}
