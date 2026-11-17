using PsicoSaaS.Application.Abstractions;
using PsicoSaaS.Domain.Enums;

namespace PsicoSaaS.Application.Authorization;

/// <summary>
/// Regras de autorização por papel na organização ativa. Um membro com vários papéis recebe a
/// união das permissões. Papéis administrativos nunca concedem acesso clínico.
/// </summary>
/// <remarks>
/// Matriz de pacientes (dados administrativos):
/// <list type="bullet">
/// <item>Owner, ClinicAdmin, Receptionist: veem, cadastram e editam todos; gerenciam vínculos.</item>
/// <item>Financial: vê todos (necessário para cobranças), somente leitura.</item>
/// <item>Psychologist: vê e edita apenas pacientes com vínculo ativo; ao cadastrar, é vinculado.</item>
/// </list>
/// </remarks>
public static class AccessRules
{
    public static bool CanViewAllPatients(TenantInfo tenant) =>
        Has(tenant).IsInAnyRole(OrganizationRole.Owner, OrganizationRole.ClinicAdmin, OrganizationRole.Receptionist, OrganizationRole.Financial);

    public static bool CanCreatePatients(TenantInfo tenant) =>
        Has(tenant).IsInAnyRole(OrganizationRole.Owner, OrganizationRole.ClinicAdmin, OrganizationRole.Receptionist, OrganizationRole.Psychologist);

    public static bool CanEditAnyPatient(TenantInfo tenant) =>
        Has(tenant).IsInAnyRole(OrganizationRole.Owner, OrganizationRole.ClinicAdmin, OrganizationRole.Receptionist);

    /// <summary>Psicólogo pode editar dados administrativos dos pacientes vinculados a ele.</summary>
    public static bool CanEditPatient(TenantInfo tenant, bool isAssignedToCurrentUser) =>
        CanEditAnyPatient(tenant) || (isAssignedToCurrentUser && Has(tenant).IsInRole(OrganizationRole.Psychologist));

    public static bool CanManagePatientAssignments(TenantInfo tenant) =>
        Has(tenant).IsInAnyRole(OrganizationRole.Owner, OrganizationRole.ClinicAdmin, OrganizationRole.Receptionist);

    /// <summary>Agenda completa da organização (Financial em modo leitura, para cobranças).</summary>
    public static bool CanViewAllAppointments(TenantInfo tenant) =>
        Has(tenant).IsInAnyRole(OrganizationRole.Owner, OrganizationRole.ClinicAdmin, OrganizationRole.Receptionist, OrganizationRole.Financial);

    public static bool CanManageAnyAppointment(TenantInfo tenant) =>
        Has(tenant).IsInAnyRole(OrganizationRole.Owner, OrganizationRole.ClinicAdmin, OrganizationRole.Receptionist);

    /// <summary>Psicólogo agenda e altera apenas as próprias consultas.</summary>
    public static bool CanManageAppointment(TenantInfo tenant, Guid professionalUserId) =>
        CanManageAnyAppointment(tenant)
        || (Has(tenant).IsInRole(OrganizationRole.Psychologist) && professionalUserId == tenant.UserId);

    /// <summary>
    /// Acesso clínico (prontuário e áudio): exige papel Psychologist E vínculo ativo com o paciente.
    /// Nenhum papel administrativo concede acesso clínico, mesmo Owner.
    /// </summary>
    public static bool CanAccessClinical(TenantInfo tenant, bool isAssignedToPatient) =>
        Has(tenant).IsInRole(OrganizationRole.Psychologist) && isAssignedToPatient;

    /// <summary>Cobranças, pagamentos e relatórios financeiros (sem acesso clínico).</summary>
    public static bool CanManageFinance(TenantInfo tenant) =>
        Has(tenant).IsInAnyRole(OrganizationRole.Owner, OrganizationRole.ClinicAdmin, OrganizationRole.Financial);

    /// <summary>Dados da organização e instruções de pagamento.</summary>
    public static bool CanManageOrganizationSettings(TenantInfo tenant) =>
        Has(tenant).IsInAnyRole(OrganizationRole.Owner, OrganizationRole.ClinicAdmin);

    public static bool CanManageTeam(TenantInfo tenant) =>
        Has(tenant).IsInAnyRole(OrganizationRole.Owner, OrganizationRole.ClinicAdmin);

    /// <summary>Somente Owner concede ou retira o papel Owner.</summary>
    public static bool CanGrantRole(TenantInfo tenant, OrganizationRole role) =>
        role == OrganizationRole.Owner ? Has(tenant).IsInRole(OrganizationRole.Owner) : CanManageTeam(tenant);

    private static TenantInfo Has(TenantInfo tenant)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        return tenant;
    }
}
