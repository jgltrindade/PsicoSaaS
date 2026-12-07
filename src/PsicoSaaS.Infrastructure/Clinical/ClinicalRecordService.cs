using Microsoft.EntityFrameworkCore;
using PsicoSaaS.Application.Abstractions;
using PsicoSaaS.Application.Authorization;
using PsicoSaaS.Application.Clinical;
using PsicoSaaS.Domain.Entities;
using PsicoSaaS.Domain.Enums;
using PsicoSaaS.Domain.Exceptions;
using PsicoSaaS.Infrastructure.Persistence;

namespace PsicoSaaS.Infrastructure.Clinical;

/// <summary>
/// Prontuário e áudio. Regras:
/// <list type="bullet">
/// <item>Somente Psychologist com vínculo ativo com o paciente (403 para outros papéis; 404 sem vínculo).</item>
/// <item>Rascunho: visível e editável apenas pelo autor. Finalizado: visível a psicólogos vinculados,
/// imutável; correções por adendo do autor.</item>
/// <item>Texto e áudio criptografados com Data Protection; auditoria de leitura sem conteúdo.</item>
/// </list>
/// </summary>
public sealed class ClinicalRecordService(
    AppDbContext db,
    ITenantContext tenantContext,
    IClinicalDataProtector protector,
    IAudioStorage audioStorage,
    IAuditLogger auditLogger,
    TimeProvider timeProvider) : IClinicalRecordService
{
    private const string RecordNotFound = "Registro clínico não encontrado.";
    private const string AudioNotFound = "Gravação não encontrada.";

    private DateTime UtcNow => timeProvider.GetUtcNow().UtcDateTime;

    private Guid CurrentUserId => tenantContext.Required.UserId;

    public async Task<IReadOnlyList<ClinicalRecordSummaryDto>> ListForPatientAsync(Guid patientId, CancellationToken cancellationToken)
    {
        await EnsureClinicalAccessAsync(patientId, cancellationToken);
        var userId = CurrentUserId;

        return await (
                from record in db.ClinicalRecords
                join author in db.Users on record.AuthorUserId equals author.Id
                join appointment in db.Appointments on record.AppointmentId equals (Guid?)appointment.Id into appointments
                from appointment in appointments.DefaultIfEmpty()
                where record.PatientId == patientId
                      && (record.Status == ClinicalRecordStatus.Finalized || record.AuthorUserId == userId)
                orderby record.CreatedAtUtc descending
                select new ClinicalRecordSummaryDto(
                    record.Id,
                    record.AppointmentId,
                    appointment != null ? appointment.StartsAtUtc : null,
                    record.AuthorUserId,
                    author.FullName,
                    record.Status,
                    record.CreatedAtUtc,
                    record.FinalizedAtUtc,
                    record.Addenda.Count))
            .AsNoTracking()
            .ToListAsync(cancellationToken);
    }

    public async Task<ClinicalRecordDto> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var record = await LoadRecordAsync(id, cancellationToken);
        auditLogger.Record("clinical.record.viewed", nameof(ClinicalRecord), record.Id.ToString());
        await db.SaveChangesAsync(cancellationToken);
        return await ToDtoAsync(record, cancellationToken);
    }

    public async Task<ClinicalRecordDto?> GetForAppointmentAsync(Guid appointmentId, CancellationToken cancellationToken)
    {
        var appointment = await LoadAppointmentAsync(appointmentId, cancellationToken);
        await EnsureClinicalAccessAsync(appointment.PatientId, cancellationToken);

        var userId = CurrentUserId;
        var recordId = await db.ClinicalRecords
            .Where(r => r.AppointmentId == appointmentId && (r.Status == ClinicalRecordStatus.Finalized || r.AuthorUserId == userId))
            .Select(r => (Guid?)r.Id)
            .SingleOrDefaultAsync(cancellationToken);

        return recordId is { } existing ? await GetAsync(existing, cancellationToken) : null;
    }

    public async Task<ClinicalRecordDto> CreateAsync(Guid patientId, CreateClinicalRecordRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        await EnsureClinicalAccessAsync(patientId, cancellationToken);

        if (request.AppointmentId is { } appointmentId)
        {
            var appointment = await LoadAppointmentAsync(appointmentId, cancellationToken);
            if (appointment.PatientId != patientId)
            {
                throw new BusinessRuleException("clinical.appointment-mismatch", "A consulta informada não é deste paciente.");
            }

            EnsureOwnAppointment(appointment, "registrar o atendimento");
            if (appointment.Status == AppointmentStatus.Cancelled)
            {
                throw new BusinessRuleException("clinical.appointment-cancelled", "Não é possível registrar atendimento de consulta cancelada.");
            }

            if (await db.ClinicalRecords.AnyAsync(r => r.AppointmentId == appointmentId, cancellationToken))
            {
                throw new BusinessRuleException("clinical.record-exists", "Já existe um registro clínico para esta consulta.");
            }
        }

        var record = new ClinicalRecord(
            tenantContext.Required.OrganizationId,
            patientId,
            request.AppointmentId,
            CurrentUserId,
            protector.ProtectText(request.Content),
            UtcNow,
            ProtectOptional(request.NextSessionNotes));

        db.ClinicalRecords.Add(record);
        auditLogger.Record("clinical.record.created", nameof(ClinicalRecord), record.Id.ToString());
        await db.SaveChangesAsync(cancellationToken);

        return await ToDtoAsync(record, cancellationToken);
    }

    public async Task<ClinicalRecordDto> UpdateDraftAsync(Guid id, string content, string? nextSessionNotes, CancellationToken cancellationToken)
    {
        var record = await LoadRecordAsync(id, cancellationToken);
        EnsureAuthor(record);

        record.UpdateDraft(protector.ProtectText(content), ProtectOptional(nextSessionNotes), UtcNow);
        auditLogger.Record("clinical.record.updated", nameof(ClinicalRecord), record.Id.ToString());
        await db.SaveChangesAsync(cancellationToken);

        return await ToDtoAsync(record, cancellationToken);
    }

    public async Task<ClinicalRecordDto> FinalizeAsync(Guid id, CancellationToken cancellationToken)
    {
        var record = await LoadRecordAsync(id, cancellationToken);
        EnsureAuthor(record);

        record.Finalize(UtcNow);
        auditLogger.Record("clinical.record.finalized", nameof(ClinicalRecord), record.Id.ToString());
        await db.SaveChangesAsync(cancellationToken);

        return await ToDtoAsync(record, cancellationToken);
    }

    public async Task<ClinicalRecordDto> AddAddendumAsync(Guid id, CreateAddendumRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var record = await LoadRecordAsync(id, cancellationToken);
        EnsureAuthor(record);

        var addendum = record.AddAddendum(
            CurrentUserId,
            protector.ProtectText(request.Content),
            protector.ProtectText(request.Reason.Trim()),
            UtcNow);

        // Adicionado pela navegação do agregado; registra explicitamente para o EF tratar como novo.
        db.ClinicalRecordAddenda.Add(addendum);
        auditLogger.Record("clinical.record.addendum-created", nameof(ClinicalRecord), record.Id.ToString());
        await db.SaveChangesAsync(cancellationToken);

        return await ToDtoAsync(record, cancellationToken);
    }

    public async Task<ClinicalSessionContextDto> GetSessionContextAsync(Guid appointmentId, CancellationToken cancellationToken)
    {
        var appointment = await LoadAppointmentAsync(appointmentId, cancellationToken);
        await EnsureClinicalAccessAsync(appointment.PatientId, cancellationToken);

        var completedBefore = await db.Appointments.CountAsync(
            a => a.PatientId == appointment.PatientId
                 && a.ProfessionalUserId == appointment.ProfessionalUserId
                 && a.Status == AppointmentStatus.Completed
                 && a.StartsAtUtc < appointment.StartsAtUtc,
            cancellationToken);

        var nextAppointmentAt = await db.Appointments
            .Where(a => a.PatientId == appointment.PatientId
                        && a.ProfessionalUserId == appointment.ProfessionalUserId
                        && (a.Status == AppointmentStatus.Scheduled || a.Status == AppointmentStatus.Confirmed)
                        && a.StartsAtUtc > appointment.StartsAtUtc)
            .OrderBy(a => a.StartsAtUtc)
            .Select(a => (DateTime?)a.StartsAtUtc)
            .FirstOrDefaultAsync(cancellationToken);

        // Sessão de referência: a data da consulta do registro, ou a criação para registros avulsos.
        var previous = await (
                from record in db.ClinicalRecords
                join author in db.Users on record.AuthorUserId equals author.Id
                join other in db.Appointments on record.AppointmentId equals (Guid?)other.Id into others
                from other in others.DefaultIfEmpty()
                let sessionAt = other != null ? other.StartsAtUtc : record.CreatedAtUtc
                where record.PatientId == appointment.PatientId
                      && record.Status == ClinicalRecordStatus.Finalized
                      && record.AppointmentId != appointmentId
                      && sessionAt < appointment.StartsAtUtc
                orderby sessionAt descending
                select new { record.Id, record.AppointmentId, SessionAtUtc = sessionAt, AuthorName = author.FullName, record.NextSessionNotesProtected })
            .AsNoTracking()
            .FirstOrDefaultAsync(cancellationToken);

        if (previous is null)
        {
            return new ClinicalSessionContextDto(completedBefore + 1, null, nextAppointmentAt);
        }

        string? notes = null;
        if (previous.NextSessionNotesProtected is { } protectedNotes)
        {
            notes = protector.UnprotectText(protectedNotes);
            auditLogger.Record("clinical.record.next-session-viewed", nameof(ClinicalRecord), previous.Id.ToString());
            await db.SaveChangesAsync(cancellationToken);
        }

        return new ClinicalSessionContextDto(
            completedBefore + 1,
            new ClinicalPreviousSessionDto(previous.Id, previous.AppointmentId, previous.SessionAtUtc, previous.AuthorName, notes),
            nextAppointmentAt);
    }

    public async Task<IReadOnlyList<AudioRecordingDto>> ListAudioAsync(Guid appointmentId, CancellationToken cancellationToken)
    {
        var appointment = await LoadAppointmentAsync(appointmentId, cancellationToken);
        await EnsureClinicalAccessAsync(appointment.PatientId, cancellationToken);
        var userId = CurrentUserId;

        return await (
                from audio in db.AudioRecordings
                join author in db.Users on audio.AuthorUserId equals author.Id
                where audio.AppointmentId == appointmentId && audio.DeletedAtUtc == null
                orderby audio.CreatedAtUtc
                select new AudioRecordingDto(
                    audio.Id,
                    audio.AppointmentId,
                    author.FullName,
                    audio.ContentType,
                    audio.SizeBytes,
                    audio.DurationSeconds,
                    audio.ConsentConfirmedAtUtc,
                    audio.CreatedAtUtc,
                    audio.AuthorUserId == userId))
            .AsNoTracking()
            .ToListAsync(cancellationToken);
    }

    public async Task<AudioRecordingDto> UploadAudioAsync(Guid appointmentId, AudioUpload upload, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(upload);
        var appointment = await LoadAppointmentAsync(appointmentId, cancellationToken);
        await EnsureClinicalAccessAsync(appointment.PatientId, cancellationToken);
        EnsureOwnAppointment(appointment, "gravar áudio");

        if (appointment.Status is AppointmentStatus.Cancelled or AppointmentStatus.NoShow)
        {
            throw new BusinessRuleException("clinical.audio-appointment", "Não é possível anexar áudio a consulta cancelada ou com falta.");
        }

        if (!upload.ConsentConfirmed)
        {
            throw new BusinessRuleException("clinical.audio-consent", "Confirme a ciência e a autorização do paciente para a gravação.");
        }

        var now = UtcNow;
        var storageKey = await audioStorage.SaveAsync(upload.Content, cancellationToken);
        try
        {
            var recording = new AudioRecording(
                appointment.OrganizationId,
                appointment.PatientId,
                appointment.Id,
                CurrentUserId,
                storageKey,
                upload.ContentType,
                upload.Content.LongLength,
                upload.DurationSeconds,
                now,
                now);

            db.AudioRecordings.Add(recording);
            auditLogger.Record("clinical.audio.uploaded", nameof(AudioRecording), recording.Id.ToString(), new { recording.SizeBytes, recording.ContentType });
            await db.SaveChangesAsync(cancellationToken);

            return (await ListAudioAsync(appointmentId, cancellationToken)).Single(a => a.Id == recording.Id);
        }
        catch
        {
            // Sem metadados no banco, o arquivo seria órfão: remove antes de propagar o erro.
            await audioStorage.DeleteAsync(storageKey, CancellationToken.None);
            throw;
        }
    }

    public async Task<AudioContent> ReadAudioAsync(Guid audioId, CancellationToken cancellationToken)
    {
        var recording = await LoadAudioAsync(audioId, cancellationToken);
        var content = await audioStorage.ReadAsync(recording.StorageKey, cancellationToken);

        auditLogger.Record("clinical.audio.played", nameof(AudioRecording), recording.Id.ToString());
        await db.SaveChangesAsync(cancellationToken);

        return new AudioContent(content, recording.ContentType);
    }

    public async Task DeleteAudioAsync(Guid audioId, CancellationToken cancellationToken)
    {
        var recording = await LoadAudioAsync(audioId, cancellationToken);
        if (recording.AuthorUserId != CurrentUserId)
        {
            throw new ForbiddenAccessException("Somente quem gravou o áudio pode excluí-lo.");
        }

        recording.MarkDeleted(UtcNow);
        auditLogger.Record("clinical.audio.deleted", nameof(AudioRecording), recording.Id.ToString());
        await db.SaveChangesAsync(cancellationToken);
        await audioStorage.DeleteAsync(recording.StorageKey, cancellationToken);
    }

    /// <summary>Psicólogo com vínculo ativo; outros papéis recebem 403 e psicólogo sem vínculo, 404.</summary>
    private async Task EnsureClinicalAccessAsync(Guid patientId, CancellationToken cancellationToken)
    {
        var tenant = tenantContext.Required;
        if (!tenant.IsInRole(OrganizationRole.Psychologist))
        {
            throw new ForbiddenAccessException("O acesso ao prontuário é restrito a psicólogos vinculados ao paciente.");
        }

        var userId = tenant.UserId;
        var isAssigned = await db.PatientProfessionalAssignments
            .AnyAsync(a => a.PatientId == patientId && a.ProfessionalUserId == userId && a.IsActive, cancellationToken);

        if (!AccessRules.CanAccessClinical(tenant, isAssigned))
        {
            throw new NotFoundException("Paciente não encontrado.");
        }
    }

    private async Task<ClinicalRecord> LoadRecordAsync(Guid id, CancellationToken cancellationToken)
    {
        if (!tenantContext.Required.IsInRole(OrganizationRole.Psychologist))
        {
            throw new ForbiddenAccessException("O acesso ao prontuário é restrito a psicólogos vinculados ao paciente.");
        }

        var record = await db.ClinicalRecords.Include(r => r.Addenda).SingleOrDefaultAsync(r => r.Id == id, cancellationToken)
            ?? throw new NotFoundException(RecordNotFound);

        // Rascunho de outro profissional não é exposto (nem sua existência).
        if (record.Status == ClinicalRecordStatus.Draft && record.AuthorUserId != CurrentUserId)
        {
            throw new NotFoundException(RecordNotFound);
        }

        await EnsureClinicalAccessAsync(record.PatientId, cancellationToken);
        return record;
    }

    private async Task<AudioRecording> LoadAudioAsync(Guid audioId, CancellationToken cancellationToken)
    {
        if (!tenantContext.Required.IsInRole(OrganizationRole.Psychologist))
        {
            throw new ForbiddenAccessException("O acesso às gravações é restrito a psicólogos vinculados ao paciente.");
        }

        var recording = await db.AudioRecordings.SingleOrDefaultAsync(a => a.Id == audioId && a.DeletedAtUtc == null, cancellationToken)
            ?? throw new NotFoundException(AudioNotFound);

        await EnsureClinicalAccessAsync(recording.PatientId, cancellationToken);
        return recording;
    }

    private async Task<Appointment> LoadAppointmentAsync(Guid appointmentId, CancellationToken cancellationToken) =>
        await db.Appointments.AsNoTracking().SingleOrDefaultAsync(a => a.Id == appointmentId, cancellationToken)
        ?? throw new NotFoundException("Consulta não encontrada.");

    private void EnsureOwnAppointment(Appointment appointment, string action)
    {
        if (appointment.ProfessionalUserId != CurrentUserId)
        {
            throw new ForbiddenAccessException($"Somente o psicólogo responsável pela consulta pode {action}.");
        }
    }

    /// <summary>Texto opcional: vazio vira <c>null</c> (nada é gravado); senão, protegido como o texto clínico.</summary>
    private string? ProtectOptional(string? text) =>
        string.IsNullOrWhiteSpace(text) ? null : protector.ProtectText(text.Trim());

    private void EnsureAuthor(ClinicalRecord record)
    {
        if (record.AuthorUserId != CurrentUserId)
        {
            throw new ForbiddenAccessException("Somente o autor pode alterar o registro clínico.");
        }
    }

    private async Task<ClinicalRecordDto> ToDtoAsync(ClinicalRecord record, CancellationToken cancellationToken)
    {
        var authorIds = record.Addenda.Select(a => a.AuthorUserId).Append(record.AuthorUserId).Distinct().ToList();
        var names = await db.Users.Where(u => authorIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, cancellationToken);
        var patientName = await db.Patients.Where(p => p.Id == record.PatientId).Select(p => p.FullName).SingleAsync(cancellationToken);

        var isAuthor = record.AuthorUserId == CurrentUserId;
        var isDraft = record.Status == ClinicalRecordStatus.Draft;

        return new ClinicalRecordDto(
            record.Id,
            record.PatientId,
            patientName,
            record.AppointmentId,
            record.AuthorUserId,
            names.GetValueOrDefault(record.AuthorUserId, string.Empty),
            record.Status,
            protector.UnprotectText(record.ContentProtected),
            record.NextSessionNotesProtected is { } notes ? protector.UnprotectText(notes) : null,
            record.CreatedAtUtc,
            record.UpdatedAtUtc,
            record.FinalizedAtUtc,
            record.Addenda
                .OrderBy(a => a.CreatedAtUtc)
                .Select(a => new ClinicalAddendumDto(
                    a.Id,
                    names.GetValueOrDefault(a.AuthorUserId, string.Empty),
                    protector.UnprotectText(a.ContentProtected),
                    protector.UnprotectText(a.ReasonProtected),
                    a.CreatedAtUtc))
                .ToList(),
            new ClinicalRecordPermissionsDto(isAuthor && isDraft, isAuthor && isDraft, isAuthor && !isDraft));
    }
}
