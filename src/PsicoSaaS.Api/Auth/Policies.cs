using Microsoft.AspNetCore.Authorization;
using PsicoSaaS.Domain.Enums;

namespace PsicoSaaS.Api.Auth;

/// <summary>
/// Políticas por papel (camada HTTP). As regras dependentes do recurso — por exemplo, psicólogo
/// só acessar paciente vinculado — ficam nos serviços (<c>AccessRules</c>), que são a fonte final.
/// </summary>
internal static class Policies
{
    public const string PatientsWrite = "patients:write";
    public const string PatientAssignmentsManage = "patients:assignments";
    public const string TeamManage = "team:manage";
    public const string AppointmentsWrite = "appointments:write";

    /// <summary>Somente psicólogos; o vínculo com o paciente é verificado no serviço.</summary>
    public const string ClinicalAccess = "clinical:access";

    public const string FinanceAccess = "finance:access";

    public const string OrganizationSettings = "organization:settings";

    /// <summary>Consulta da trilha de auditoria (eventos de segurança e operações administrativas).</summary>
    public const string AuditView = "audit:view";

    public static AuthorizationBuilder AddApiPolicies(this AuthorizationBuilder builder) => builder
        .AddPolicy(PatientsWrite, p => p.RequireRole(
            Role(OrganizationRole.Owner), Role(OrganizationRole.ClinicAdmin), Role(OrganizationRole.Receptionist), Role(OrganizationRole.Psychologist)))
        .AddPolicy(PatientAssignmentsManage, p => p.RequireRole(
            Role(OrganizationRole.Owner), Role(OrganizationRole.ClinicAdmin), Role(OrganizationRole.Receptionist)))
        .AddPolicy(TeamManage, p => p.RequireRole(
            Role(OrganizationRole.Owner), Role(OrganizationRole.ClinicAdmin)))
        .AddPolicy(AppointmentsWrite, p => p.RequireRole(
            Role(OrganizationRole.Owner), Role(OrganizationRole.ClinicAdmin), Role(OrganizationRole.Receptionist), Role(OrganizationRole.Psychologist)))
        .AddPolicy(ClinicalAccess, p => p.RequireRole(Role(OrganizationRole.Psychologist)))
        .AddPolicy(FinanceAccess, p => p.RequireRole(
            Role(OrganizationRole.Owner), Role(OrganizationRole.ClinicAdmin), Role(OrganizationRole.Financial)))
        .AddPolicy(OrganizationSettings, p => p.RequireRole(Role(OrganizationRole.Owner), Role(OrganizationRole.ClinicAdmin)))
        .AddPolicy(AuditView, p => p.RequireRole(Role(OrganizationRole.Owner), Role(OrganizationRole.ClinicAdmin)));

    private static string Role(OrganizationRole role) => role.ToString();
}
