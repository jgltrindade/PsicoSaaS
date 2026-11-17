using PsicoSaaS.Domain.Common;

namespace PsicoSaaS.Domain.Entities;

/// <summary>
/// Vínculo entre paciente e psicólogo da mesma organização. É a base do acesso clínico:
/// um psicólogo só acessa dados de pacientes com vínculo ativo. Vínculos encerrados são
/// preservados (histórico) e podem ser reativados.
/// </summary>
public class PatientProfessionalAssignment : ITenantOwned
{
    private PatientProfessionalAssignment()
    {
    }

    public PatientProfessionalAssignment(Guid organizationId, Guid patientId, Guid professionalUserId, DateTime nowUtc)
    {
        Id = Guid.CreateVersion7();
        OrganizationId = organizationId;
        PatientId = patientId;
        ProfessionalUserId = professionalUserId;
        IsActive = true;
        AssignedAtUtc = nowUtc;
    }

    public Guid Id { get; private set; }

    public Guid OrganizationId { get; private set; }

    public Guid PatientId { get; private set; }

    public Guid ProfessionalUserId { get; private set; }

    public bool IsActive { get; private set; }

    public DateTime AssignedAtUtc { get; private set; }

    public DateTime? EndedAtUtc { get; private set; }

    public void End(DateTime nowUtc)
    {
        if (!IsActive)
        {
            return;
        }

        IsActive = false;
        EndedAtUtc = nowUtc;
    }

    public void Reactivate(DateTime nowUtc)
    {
        IsActive = true;
        AssignedAtUtc = nowUtc;
        EndedAtUtc = null;
    }
}
