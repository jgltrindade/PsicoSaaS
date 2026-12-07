using Microsoft.EntityFrameworkCore;
using PsicoSaaS.Application.MindMaps;
using PsicoSaaS.Domain.Entities;
using PsicoSaaS.Domain.Enums;
using PsicoSaaS.Infrastructure.Persistence;

namespace PsicoSaaS.Infrastructure.MindMaps;

/// <summary>Persistência e consultas do mapa mental (EF Core, filtro global de organização).</summary>
public sealed class EfMindMapStore(AppDbContext db) : IMindMapRepository, IMindMapQueries, IPatientClinicalAccess
{
    public Task<bool> IsAssignedAsync(Guid patientId, Guid professionalUserId, CancellationToken cancellationToken) =>
        db.PatientProfessionalAssignments.AnyAsync(
            a => a.PatientId == patientId && a.ProfessionalUserId == professionalUserId && a.IsActive, cancellationToken);

    public Task<PatientMindMap?> FindByPatientAsync(Guid patientId, CancellationToken cancellationToken) =>
        db.PatientMindMaps.SingleOrDefaultAsync(m => m.PatientId == patientId, cancellationToken);

    public void Add(PatientMindMap map) => db.PatientMindMaps.Add(map);

    public void AddImage(MindMapImage image) => db.MindMapImages.Add(image);

    public Task<MindMapImage?> FindImageAsync(Guid imageId, CancellationToken cancellationToken) =>
        db.MindMapImages.AsNoTracking().SingleOrDefaultAsync(i => i.Id == imageId, cancellationToken);

    public async Task<MindMapReferences> GetReferencesAsync(Guid patientId, CancellationToken cancellationToken)
    {
        var audios = await db.AudioRecordings
            .Where(a => a.PatientId == patientId && a.DeletedAtUtc == null)
            .Select(a => a.Id)
            .ToListAsync(cancellationToken);
        var records = await db.ClinicalRecords
            .Where(r => r.PatientId == patientId && r.Status == ClinicalRecordStatus.Finalized)
            .Select(r => r.Id)
            .ToListAsync(cancellationToken);
        var images = await db.MindMapImages
            .Where(i => i.PatientId == patientId)
            .Select(i => i.Id)
            .ToListAsync(cancellationToken);

        return new MindMapReferences(audios.ToHashSet(), records.ToHashSet(), images.ToHashSet());
    }

    public async Task<MindMapMaterialDto> GetMaterialAsync(Guid patientId, CancellationToken cancellationToken)
    {
        var records = await (
                from record in db.ClinicalRecords
                join author in db.Users on record.AuthorUserId equals author.Id
                join appointment in db.Appointments on record.AppointmentId equals (Guid?)appointment.Id into appointments
                from appointment in appointments.DefaultIfEmpty()
                where record.PatientId == patientId && record.Status == ClinicalRecordStatus.Finalized
                orderby record.CreatedAtUtc descending
                select new MindMapRecordOptionDto(
                    record.Id,
                    record.AppointmentId,
                    appointment != null ? appointment.StartsAtUtc : null,
                    record.CreatedAtUtc,
                    author.FullName))
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var audios = await (
                from audio in db.AudioRecordings
                join appointment in db.Appointments on audio.AppointmentId equals appointment.Id
                join author in db.Users on audio.AuthorUserId equals author.Id
                where audio.PatientId == patientId && audio.DeletedAtUtc == null
                orderby appointment.StartsAtUtc descending, audio.CreatedAtUtc
                select new MindMapAudioOptionDto(audio.Id, audio.AppointmentId, appointment.StartsAtUtc, audio.DurationSeconds, author.FullName))
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var images = await db.MindMapImages
            .Where(i => i.PatientId == patientId)
            .OrderByDescending(i => i.CreatedAtUtc)
            .Select(i => new MindMapImageDto(i.Id, i.ContentType, i.SizeBytes, i.CreatedAtUtc))
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        return new MindMapMaterialDto(records, audios, images);
    }

    public Task<string?> GetUserNameAsync(Guid userId, CancellationToken cancellationToken) =>
        db.Users.Where(u => u.Id == userId).Select(u => u.FullName).SingleOrDefaultAsync(cancellationToken);
}
