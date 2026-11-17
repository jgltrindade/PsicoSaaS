using Microsoft.EntityFrameworkCore;
using PsicoSaaS.Application.Abstractions;
using PsicoSaaS.Application.Authorization;
using PsicoSaaS.Application.Common;
using PsicoSaaS.Application.Patients;
using PsicoSaaS.Domain.Common;
using PsicoSaaS.Domain.Entities;
using PsicoSaaS.Domain.Enums;
using PsicoSaaS.Domain.Exceptions;
using PsicoSaaS.Infrastructure.Persistence;

namespace PsicoSaaS.Infrastructure.Patients;

/// <summary>
/// Cadastro administrativo de pacientes. O filtro global já restringe à organização ativa;
/// aqui se aplica a segunda camada: psicólogo sem papel administrativo só enxerga pacientes
/// vinculados a ele. Paciente fora do escopo responde 404 (não revela existência).
/// </summary>
public sealed class PatientService(
    AppDbContext db,
    ITenantContext tenantContext,
    IAuditLogger auditLogger,
    TimeProvider timeProvider) : IPatientService
{
    private const string PatientNotFound = "Paciente não encontrado.";

    private DateTime UtcNow => timeProvider.GetUtcNow().UtcDateTime;

    public async Task<PagedResult<PatientListItemDto>> ListAsync(PatientListQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var (page, pageSize) = Paging.Normalize(query.Page, query.PageSize);

        var patients = VisiblePatients();

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            var digits = BrazilianFormats.Digits(term);
            patients = digits.Length >= 3
                ? patients.Where(p => p.FullName.Contains(term) || p.Phone.Contains(digits))
                : patients.Where(p => p.FullName.Contains(term));
        }

        if (query.Status is { } status)
        {
            patients = patients.Where(p => p.Status == status);
        }

        if (query.ProfessionalUserId is { } professionalUserId)
        {
            patients = patients.Where(p => p.Assignments.Any(a => a.IsActive && a.ProfessionalUserId == professionalUserId));
        }

        var total = await patients.CountAsync(cancellationToken);
        var rows = await patients
            .OrderBy(p => p.FullName)
            .ThenBy(p => p.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(p => new { p.Id, p.FullName, p.Phone, p.Email, p.Status })
            .ToListAsync(cancellationToken);

        var professionals = await LoadProfessionalsAsync(rows.Select(r => r.Id).ToList(), cancellationToken);
        var items = rows
            .Select(r => new PatientListItemDto(r.Id, r.FullName, r.Phone, r.Email, r.Status, professionals.GetValueOrDefault(r.Id, [])))
            .ToList();

        return new PagedResult<PatientListItemDto>(items, page, pageSize, total);
    }

    public async Task<PatientDetailDto> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var patient = await VisiblePatients().AsNoTracking().SingleOrDefaultAsync(p => p.Id == id, cancellationToken)
            ?? throw new NotFoundException(PatientNotFound);

        return await ToDetailAsync(patient, cancellationToken);
    }

    public async Task<PatientDetailDto> CreateAsync(CreatePatientRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var tenant = tenantContext.Required;
        if (!AccessRules.CanCreatePatients(tenant))
        {
            throw new ForbiddenAccessException("Seu papel não permite cadastrar pacientes.");
        }

        var professionalIds = request.ProfessionalUserIds.Distinct().ToHashSet();
        if (professionalIds.Count > 0 && !AccessRules.CanManagePatientAssignments(tenant)
            && !professionalIds.SetEquals([tenant.UserId]))
        {
            throw new ForbiddenAccessException("Seu papel não permite vincular pacientes a outros profissionais.");
        }

        // Quem atende e cadastra o paciente passa a ser responsável por ele.
        if (tenant.IsInRole(OrganizationRole.Psychologist))
        {
            professionalIds.Add(tenant.UserId);
        }

        var data = ToPatientData(request);
        await EnsureCpfIsUniqueAsync(data.Cpf, patientId: null, cancellationToken);
        await EnsureProfessionalsAsync(professionalIds, cancellationToken);

        var now = UtcNow;
        var patient = new Patient(tenant.OrganizationId, data, now);
        db.Patients.Add(patient);
        foreach (var professionalId in professionalIds)
        {
            db.PatientProfessionalAssignments.Add(new PatientProfessionalAssignment(tenant.OrganizationId, patient.Id, professionalId, now));
        }

        auditLogger.Record("patient.created", nameof(Patient), patient.Id.ToString(), new { Assignments = professionalIds.Count });
        await db.SaveChangesAsync(cancellationToken);

        return await GetAsync(patient.Id, cancellationToken);
    }

    public async Task<PatientDetailDto> UpdateAsync(Guid id, UpdatePatientRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var tenant = tenantContext.Required;
        var patient = await VisiblePatients().SingleOrDefaultAsync(p => p.Id == id, cancellationToken)
            ?? throw new NotFoundException(PatientNotFound);

        if (!AccessRules.CanEditPatient(tenant, await IsAssignedToCurrentUserAsync(id, cancellationToken)))
        {
            throw new ForbiddenAccessException("Seu papel não permite editar este paciente.");
        }

        var data = ToPatientData(request);
        await EnsureCpfIsUniqueAsync(data.Cpf, id, cancellationToken);

        patient.Update(data, request.Status!.Value, UtcNow);
        auditLogger.Record("patient.updated", nameof(Patient), id.ToString(), new { Status = patient.Status.ToString() });
        await db.SaveChangesAsync(cancellationToken);

        return await GetAsync(id, cancellationToken);
    }

    public async Task<PatientDetailDto> AssignProfessionalAsync(Guid id, Guid professionalUserId, CancellationToken cancellationToken)
    {
        await EnsureCanManageAssignmentsAsync(id, cancellationToken);
        await EnsureProfessionalsAsync([professionalUserId], cancellationToken);

        var now = UtcNow;
        var assignment = await db.PatientProfessionalAssignments
            .SingleOrDefaultAsync(a => a.PatientId == id && a.ProfessionalUserId == professionalUserId, cancellationToken);

        if (assignment is null)
        {
            db.PatientProfessionalAssignments.Add(new PatientProfessionalAssignment(tenantContext.Required.OrganizationId, id, professionalUserId, now));
        }
        else if (!assignment.IsActive)
        {
            assignment.Reactivate(now);
        }

        auditLogger.Record("patient.assignment.added", nameof(Patient), id.ToString(), new { ProfessionalUserId = professionalUserId });
        await db.SaveChangesAsync(cancellationToken);
        return await GetAsync(id, cancellationToken);
    }

    public async Task<PatientDetailDto> UnassignProfessionalAsync(Guid id, Guid professionalUserId, CancellationToken cancellationToken)
    {
        await EnsureCanManageAssignmentsAsync(id, cancellationToken);

        var assignment = await db.PatientProfessionalAssignments
            .SingleOrDefaultAsync(a => a.PatientId == id && a.ProfessionalUserId == professionalUserId && a.IsActive, cancellationToken)
            ?? throw new NotFoundException("Vínculo não encontrado.");

        assignment.End(UtcNow);
        auditLogger.Record("patient.assignment.ended", nameof(Patient), id.ToString(), new { ProfessionalUserId = professionalUserId });
        await db.SaveChangesAsync(cancellationToken);
        return await GetAsync(id, cancellationToken);
    }

    /// <summary>Pacientes visíveis ao usuário: todos (papéis administrativos) ou apenas os vinculados.</summary>
    private IQueryable<Patient> VisiblePatients()
    {
        var tenant = tenantContext.Required;
        if (AccessRules.CanViewAllPatients(tenant))
        {
            return db.Patients;
        }

        if (tenant.IsInRole(OrganizationRole.Psychologist))
        {
            var userId = tenant.UserId;
            return db.Patients.Where(p => p.Assignments.Any(a => a.IsActive && a.ProfessionalUserId == userId));
        }

        return db.Patients.Where(_ => false);
    }

    private async Task EnsureCanManageAssignmentsAsync(Guid patientId, CancellationToken cancellationToken)
    {
        if (!await VisiblePatients().AnyAsync(p => p.Id == patientId, cancellationToken))
        {
            throw new NotFoundException(PatientNotFound);
        }

        if (!AccessRules.CanManagePatientAssignments(tenantContext.Required))
        {
            throw new ForbiddenAccessException("Seu papel não permite gerenciar vínculos de pacientes.");
        }
    }

    private Task<bool> IsAssignedToCurrentUserAsync(Guid patientId, CancellationToken cancellationToken)
    {
        var userId = tenantContext.Required.UserId;
        return db.PatientProfessionalAssignments
            .AnyAsync(a => a.PatientId == patientId && a.ProfessionalUserId == userId && a.IsActive, cancellationToken);
    }

    /// <summary>Todos devem ser psicólogos com associação ativa na organização ativa.</summary>
    private async Task EnsureProfessionalsAsync(HashSet<Guid> professionalUserIds, CancellationToken cancellationToken)
    {
        if (professionalUserIds.Count == 0)
        {
            return;
        }

        var ids = professionalUserIds.ToList();
        var valid = await db.OrganizationMemberships
            .Where(m => ids.Contains(m.UserId) && m.IsActive && m.Roles.Any(r => r.Role == OrganizationRole.Psychologist))
            .Select(m => m.UserId)
            .ToListAsync(cancellationToken);

        if (valid.Count != ids.Count)
        {
            throw new BusinessRuleException("patient.professional-invalid", "Psicólogo não encontrado nesta organização.");
        }
    }

    private async Task EnsureCpfIsUniqueAsync(string? cpf, Guid? patientId, CancellationToken cancellationToken)
    {
        if (cpf is null)
        {
            return;
        }

        // Verificação em toda a organização (não apenas nos pacientes visíveis ao usuário).
        if (await db.Patients.AnyAsync(p => p.Cpf == cpf && p.Id != patientId, cancellationToken))
        {
            throw new BusinessRuleException("patient.cpf-duplicated", "Já existe um paciente com este CPF nesta organização.");
        }
    }

    private async Task<PatientDetailDto> ToDetailAsync(Patient patient, CancellationToken cancellationToken)
    {
        var tenant = tenantContext.Required;
        var professionals = (await LoadProfessionalsAsync([patient.Id], cancellationToken)).GetValueOrDefault(patient.Id, []);
        var isAssigned = professionals.Any(p => p.UserId == tenant.UserId);

        return new PatientDetailDto(
            patient.Id,
            patient.FullName,
            patient.BirthDate,
            patient.Phone,
            patient.Email,
            patient.Cpf,
            patient.EmergencyContactName,
            patient.EmergencyContactPhone,
            patient.AdministrativeNotes,
            patient.Status,
            patient.CreatedAtUtc,
            patient.UpdatedAtUtc,
            professionals,
            new PatientPermissionsDto(
                AccessRules.CanEditPatient(tenant, isAssigned),
                AccessRules.CanManagePatientAssignments(tenant)));
    }

    private async Task<Dictionary<Guid, IReadOnlyList<ProfessionalDto>>> LoadProfessionalsAsync(List<Guid> patientIds, CancellationToken cancellationToken)
    {
        if (patientIds.Count == 0)
        {
            return [];
        }

        var rows = await (
                from assignment in db.PatientProfessionalAssignments
                join user in db.Users on assignment.ProfessionalUserId equals user.Id
                where patientIds.Contains(assignment.PatientId) && assignment.IsActive
                orderby user.FullName
                select new { assignment.PatientId, user.Id, user.FullName })
            .ToListAsync(cancellationToken);

        return rows
            .GroupBy(r => r.PatientId)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyList<ProfessionalDto>)g.Select(r => new ProfessionalDto(r.Id, r.FullName)).ToList());
    }

    private static PatientData ToPatientData(SavePatientRequest request)
    {
        // Os atributos de validação já garantiram o formato; aqui apenas normalizamos.
        BrazilianFormats.TryNormalizePhone(request.Phone, out var phone);
        string? cpf = BrazilianFormats.TryNormalizeCpf(request.Cpf, out var cpfDigits) ? cpfDigits : null;
        string? emergencyPhone = BrazilianFormats.TryNormalizePhone(request.EmergencyContactPhone, out var emergencyDigits) ? emergencyDigits : null;

        return new PatientData(
            request.FullName,
            request.BirthDate,
            phone,
            request.Email,
            cpf,
            request.EmergencyContactName,
            emergencyPhone,
            request.AdministrativeNotes);
    }
}
