namespace PsicoSaaS.Domain.Enums;

/// <summary>
/// Papéis por organização. Papéis administrativos (Owner, ClinicAdmin) não concedem
/// acesso clínico automaticamente.
/// </summary>
public enum OrganizationRole
{
    Owner = 1,
    ClinicAdmin = 2,
    Psychologist = 3,
    Receptionist = 4,
    Financial = 5,
}
