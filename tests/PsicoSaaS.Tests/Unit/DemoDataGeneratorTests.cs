using System.Text;
using PsicoSaaS.Application.Common;
using PsicoSaaS.Domain.Common;
using PsicoSaaS.Domain.Entities;
using PsicoSaaS.Domain.Enums;
using PsicoSaaS.Infrastructure.Seeding.Demo;

namespace PsicoSaaS.Tests.Unit;

/// <summary>
/// Massa de demonstração (ADR-035) gerada em memória, sem banco: volumes pedidos, cenários das 10
/// organizações, regras de agenda, financeiro, prontuário e convites, e determinismo.
/// </summary>
public sealed class DemoDataGeneratorTests
{
    private static readonly DateTime Reference = new(2026, 12, 8, 13, 0, 0, DateTimeKind.Utc);
    private const string ProtectedPrefix = "ENC:";

    public static TheoryData<DateTime> ReferenceDates => new()
    {
        Reference,
        new DateTime(2026, 6, 15, 21, 30, 0, DateTimeKind.Utc),
        new DateTime(2027, 2, 1, 10, 0, 0, DateTimeKind.Utc),
    };

    [Theory]
    [MemberData(nameof(ReferenceDates))]
    public void Volumes_ficam_nas_faixas_pedidas(DateTime now)
    {
        var all = Generate(now).Data;
        var totals = new
        {
            Organizations = all.Count,
            Users = DemoCatalog.Organizations.SelectMany(o => o.Members).Select(m => m.Email).Distinct().Count(),
            Psychologists = DemoCatalog.Organizations.SelectMany(o => o.Psychologists).Select(m => m.Email).Distinct().Count(),
            Patients = all.Sum(d => d.Patients.Count),
            Appointments = all.Sum(d => d.Appointments.Count),
            Records = all.Sum(d => d.ClinicalRecords.Count),
            Charges = all.Sum(d => d.Charges.Count),
            Payments = all.Sum(d => d.Payments.Count),
            Invitations = all.Sum(d => d.Invitations.Count),
        };
        var appointmentsByStatus = all.SelectMany(d => d.Appointments).GroupBy(a => a.Status).Select(g => $"{g.Key}={g.Count()}");
        var chargesByStatus = all.SelectMany(d => d.Charges).GroupBy(c => c.Status).Select(g => $"{g.Key}={g.Count()}");
        var report = $"{totals} | consultas: {string.Join(", ", appointmentsByStatus)} | cobranças: {string.Join(", ", chargesByStatus)}";

        Assert.Equal(10, totals.Organizations);
        Assert.InRange(totals.Users, 35, 50);
        Assert.InRange(totals.Psychologists, 20, 25);
        Assert.True(totals.Patients is >= 500 and <= 700, report);
        Assert.True(totals.Appointments is >= 1500 and <= 2500, report);
        Assert.True(totals.Records is >= 700 and <= 1000, report);
        Assert.True(totals.Charges is >= 900 and <= 1400, report);
        Assert.True(totals.Payments is >= 700 and <= 1100, report);
        Assert.True(totals.Invitations is >= 15 and <= 30, report);
    }

    [Fact]
    public void Mesma_data_de_referencia_gera_os_mesmos_dados()
    {
        Assert.Equal(Fingerprint(Generate(Reference).Data), Fingerprint(Generate(Reference).Data));
    }

    [Fact]
    public void Cenarios_seguem_o_pedido_e_os_papeis_existentes()
    {
        var specs = DemoCatalog.Organizations;
        var psychologistsPerOrg = specs.Select(s => s.Psychologists.Count()).ToList();

        Assert.Equal(4, specs.Count(s => s.Type == OrganizationType.Individual && s.Members.Length == 1 && s.Psychologists.Count() == 1));
        Assert.Equal(3, specs.Count(s => s.Type == OrganizationType.Clinic && s.Psychologists.Count() is 2 or 3));
        Assert.Equal(2, specs.Count(s => s.Type == OrganizationType.Clinic && s.Psychologists.Count() is 4 or 5));
        Assert.Equal(1, specs.Count(s => s.Type == OrganizationType.Clinic && s.Psychologists.Count() is >= 6 and <= 8));
        Assert.Equal(10, psychologistsPerOrg.Count);

        foreach (var spec in specs)
        {
            Assert.EndsWith("(Demo)", spec.Name, StringComparison.Ordinal);
            Assert.Single(spec.Members, m => m.Roles.Contains(OrganizationRole.Owner));
            Assert.All(spec.Members, m => Assert.EndsWith("@" + DemoCatalog.UserEmailDomain, m.Email, StringComparison.Ordinal));
            Assert.All(spec.Members, m => Assert.Equal(m.IsPsychologist, m.Practice is not null));
            Assert.Equal(spec.Members.Length, spec.Members.Select(m => m.Email).Distinct().Count());
        }

        // Proprietário, administração, psicólogo, recepção e financeiro aparecem no conjunto.
        var roles = specs.SelectMany(s => s.Members).SelectMany(m => m.Roles).ToHashSet();
        Assert.Equal(Enum.GetValues<OrganizationRole>().ToHashSet(), roles);
    }

    [Fact]
    public void Agenda_respeita_vinculos_status_e_nao_sobrepoe_horarios()
    {
        var (all, users) = Generate(Reference);
        var today = BusinessCalendar.ToLocalDate(Reference);

        foreach (var data in all)
        {
            var patients = data.Patients.ToDictionary(p => p.Id);
            var psychologists = data.Memberships.Where(m => m.HasRole(OrganizationRole.Psychologist)).Select(m => m.UserId).ToHashSet();
            var units = data.Units.ToDictionary(u => u.Id);

            foreach (var appointment in data.Appointments)
            {
                Assert.Equal(data.Organization.Id, appointment.OrganizationId);
                Assert.True(patients.ContainsKey(appointment.PatientId));
                Assert.Contains(appointment.ProfessionalUserId, psychologists);
                Assert.Contains(data.Assignments, a => a.PatientId == appointment.PatientId && a.ProfessionalUserId == appointment.ProfessionalUserId);
                Assert.InRange(appointment.DurationMinutes, Appointment.MinDurationMinutes, Appointment.MaxDurationMinutes);
                Assert.True(appointment.Price > 0);
                Assert.True(appointment.CreatedAtUtc <= Reference);
                Assert.True(appointment.CreatedAtUtc >= patients[appointment.PatientId].CreatedAtUtc);
                Assert.True(appointment.UnitId is null || units.ContainsKey(appointment.UnitId.Value));

                var local = TimeZoneInfo.ConvertTimeFromUtc(appointment.StartsAtUtc, BusinessCalendar.SaoPaulo);
                Assert.InRange(local.Hour, 7, 21);
                Assert.NotEqual(DayOfWeek.Sunday, local.DayOfWeek);

                if (appointment.IsOpen)
                {
                    // Em aberto: paciente ativo com vínculo ativo; no passado, só o que ainda é de hoje.
                    Assert.Equal(PatientStatus.Active, patients[appointment.PatientId].Status);
                    Assert.Contains(data.Assignments, a => a.PatientId == appointment.PatientId && a.ProfessionalUserId == appointment.ProfessionalUserId && a.IsActive);
                    Assert.True(appointment.EndsAtUtc > Reference || BusinessCalendar.ToLocalDate(appointment.StartsAtUtc) == today);
                }
                else
                {
                    Assert.True(appointment.Status == AppointmentStatus.Cancelled || appointment.StartsAtUtc <= Reference);
                }

                Assert.Equal(appointment.Status == AppointmentStatus.Cancelled, appointment.CancellationReason is not null);
            }

            Assert.All(data.Appointments.GroupBy(a => a.PatientId), g => AssertNoOverlap(g));
        }

        // Inclusive para quem atende em duas organizações.
        Assert.All(all.SelectMany(d => d.Appointments).GroupBy(a => a.ProfessionalUserId), g => AssertNoOverlap(g));

        var allAppointments = all.SelectMany(d => d.Appointments).ToList();
        foreach (var status in Enum.GetValues<AppointmentStatus>())
        {
            Assert.Contains(allAppointments, a => a.Status == status);
        }

        Assert.Contains(allAppointments, a => a.AdministrativeNotes?.Contains("Remarcada", StringComparison.Ordinal) == true);
        Assert.Contains(allAppointments, a => a.StartsAtUtc < Reference.AddDays(-150));
        Assert.Contains(allAppointments, a => a.StartsAtUtc > Reference.AddDays(45));
        Assert.Contains(allAppointments, a => a.Modality == AppointmentModality.Online);
        Assert.Contains(allAppointments, a => a.UnitId is not null);
        Assert.Equal(DemoCatalog.Organizations.SelectMany(o => o.Psychologists).Select(m => users[m.Email]).Distinct().Count(),
            allAppointments.Select(a => a.ProfessionalUserId).Distinct().Count());
    }

    [Fact]
    public void Pacientes_tem_dados_ficticios_unicos_e_situacoes_variadas()
    {
        var all = Generate(Reference).Data;
        var today = BusinessCalendar.ToLocalDate(Reference);
        var patients = all.SelectMany(d => d.Patients).ToList();

        Assert.Equal(patients.Count, patients.Select(p => p.FullName).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(patients.Count, patients.Select(p => p.Phone).Distinct().Count());
        var emails = patients.Where(p => p.Email is not null).Select(p => p.Email!).ToList();
        Assert.Equal(emails.Count, emails.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(emails, e => Assert.True(e.EndsWith("@example.com", StringComparison.Ordinal) || e.EndsWith("@example.test", StringComparison.Ordinal), e));
        Assert.All(patients, p => Assert.True(BrazilianFormats.TryNormalizePhone(p.Phone, out var phone) && phone == p.Phone, p.Phone));
        Assert.All(patients, p => Assert.Null(p.Cpf));
        Assert.DoesNotContain(patients, p => DemoCatalog.ReservedPatientNames.Contains(p.FullName));

        var ages = patients.Where(p => p.BirthDate is not null).Select(p => today.Year - p.BirthDate!.Value.Year).ToList();
        Assert.Contains(ages, a => a < 13);
        Assert.Contains(ages, a => a is >= 13 and < 18);
        Assert.Contains(ages, a => a >= 60);
        Assert.Contains(patients, p => p.BirthDate is null);
        Assert.All(patients.Where(p => p.BirthDate is { } b && b > today.AddYears(-18)), p => Assert.NotNull(p.EmergencyContactName));

        foreach (var data in all)
        {
            var byPatient = data.Appointments.ToLookup(a => a.PatientId);
            var active = data.Patients.Where(p => p.Status == PatientStatus.Active).ToList();
            bool Upcoming(Patient p) => byPatient[p.Id].Any(a => a.IsOpen && a.StartsAtUtc > Reference);
            bool Completed(Patient p) => byPatient[p.Id].Any(a => a.Status == AppointmentStatus.Completed);

            Assert.Contains(data.Patients, p => p.Status == PatientStatus.Inactive);
            Assert.Contains(active, p => Upcoming(p) && !Completed(p));                         // aguardando o primeiro atendimento
            Assert.Contains(active, p => Upcoming(p) && Completed(p));                          // em acompanhamento, com consulta marcada
            Assert.Contains(active, p => !Upcoming(p) && Completed(p));                         // sem retorno marcado
            Assert.Contains(active, p => byPatient[p.Id].Count() >= 10);                        // histórico longo
            Assert.Contains(active, p => byPatient[p.Id].Count() is >= 1 and <= 2);            // uma ou poucas consultas
            Assert.Contains(data.Patients, p => p.CreatedAtUtc >= Reference.AddDays(-30));     // novos
        }

        Assert.Contains(all.SelectMany(d => d.Patients), p => !all.SelectMany(d => d.Assignments).Any(a => a.PatientId == p.Id));
        Assert.Contains(all.SelectMany(d => d.Assignments), a => !a.IsActive);
    }

    [Fact]
    public void Financeiro_e_consistente_com_consultas_e_pagamentos()
    {
        var all = Generate(Reference).Data;
        var today = BusinessCalendar.ToLocalDate(Reference);

        foreach (var data in all)
        {
            var appointments = data.Appointments.ToDictionary(a => a.Id);
            var financeUsers = data.Memberships
                .Where(m => m.HasRole(OrganizationRole.Owner) || m.HasRole(OrganizationRole.ClinicAdmin) || m.HasRole(OrganizationRole.Financial))
                .Select(m => m.UserId)
                .ToHashSet();

            foreach (var charge in data.Charges)
            {
                var appointment = appointments[charge.AppointmentId];
                Assert.Equal(data.Organization.Id, charge.OrganizationId);
                Assert.Equal(appointment.PatientId, charge.PatientId);
                Assert.Contains(charge.CreatedByUserId, financeUsers);
                Assert.InRange(charge.Amount, 0.01m, Charge.MaxAmount);

                var payments = data.Payments.Where(p => p.ChargeId == charge.Id).ToList();
                Assert.Equal(charge.PaidAmount, payments.Sum(p => p.Amount));
                Assert.True(charge.PaidAmount <= charge.Amount);
                Assert.All(payments, p => Assert.True(p.PaidOn <= today));
                Assert.All(payments, p => Assert.Contains(p.RecordedByUserId, financeUsers));
                Assert.All(payments, p => Assert.True(p.PaidOn >= BusinessCalendar.ToLocalDate(charge.CreatedAtUtc)));

                var expected = charge.Status switch
                {
                    ChargeStatus.Pending => charge.PaidAmount == 0,
                    ChargeStatus.PartiallyPaid => charge.PaidAmount > 0 && charge.PaidAmount < charge.Amount,
                    ChargeStatus.Paid => charge.PaidAmount == charge.Amount,
                    ChargeStatus.Cancelled => charge.PaidAmount == 0,
                    ChargeStatus.Refunded => charge.PaidAmount > 0,
                    _ => false,
                };
                Assert.True(expected, $"{charge.Status} {charge.PaidAmount}/{charge.Amount}");

                // Consulta cancelada só fica com a cobrança cancelada ou estornada junto com ela.
                if (appointment.Status == AppointmentStatus.Cancelled)
                {
                    Assert.True(charge.Status is ChargeStatus.Cancelled or ChargeStatus.Refunded);
                }
            }

            // No máximo uma cobrança que conta (não cancelada) por consulta, como o índice único do banco.
            Assert.All(data.Charges.Where(c => c.Status != ChargeStatus.Cancelled).GroupBy(c => c.AppointmentId), g => Assert.Single(g));
            Assert.All(data.Payments, p => Assert.Contains(data.Charges, c => c.Id == p.ChargeId));
        }

        var charges = all.SelectMany(d => d.Charges).ToList();
        Assert.Contains(charges, c => c.Status == ChargeStatus.Paid);
        Assert.Contains(charges, c => c.Status == ChargeStatus.PartiallyPaid);
        Assert.Contains(charges, c => c.Status == ChargeStatus.Pending && c.DueDate >= today);
        Assert.Contains(charges, c => c.EffectiveStatus(today) == ChargeStatus.Overdue);
        Assert.Contains(charges, c => c.Status == ChargeStatus.Cancelled);
        Assert.Contains(charges, c => c.Status == ChargeStatus.Refunded);
        Assert.True(charges.Select(c => c.Amount).Distinct().Count() >= 10);
        Assert.Equal(Enum.GetValues<PaymentMethod>().Length, all.SelectMany(d => d.Payments).Select(p => p.Method).Distinct().Count());
        Assert.Contains(charges, c => c.Payments.Count >= 2);
    }

    [Fact]
    public void Registros_clinicos_sao_protegidos_e_ligados_a_consulta_do_autor()
    {
        var all = Generate(Reference).Data;

        foreach (var data in all)
        {
            var appointments = data.Appointments.ToDictionary(a => a.Id);
            var activeOrEndedAssignments = data.Assignments.Select(a => (a.PatientId, a.ProfessionalUserId)).ToHashSet();

            foreach (var record in data.ClinicalRecords)
            {
                Assert.StartsWith(ProtectedPrefix, record.ContentProtected, StringComparison.Ordinal);
                Assert.True(record.NextSessionNotesProtected is null || record.NextSessionNotesProtected.StartsWith(ProtectedPrefix, StringComparison.Ordinal));
                Assert.Contains((record.PatientId, record.AuthorUserId), activeOrEndedAssignments);

                if (record.AppointmentId is { } appointmentId)
                {
                    var appointment = appointments[appointmentId];
                    Assert.Equal(AppointmentStatus.Completed, appointment.Status);
                    Assert.Equal(appointment.PatientId, record.PatientId);
                    Assert.Equal(appointment.ProfessionalUserId, record.AuthorUserId);
                    Assert.True(record.CreatedAtUtc >= appointment.StartsAtUtc);
                }

                Assert.True(record.CreatedAtUtc <= Reference);
            }

            Assert.All(data.ClinicalRecords.Where(r => r.AppointmentId is not null).GroupBy(r => r.AppointmentId), g => Assert.Single(g));
            Assert.All(data.Addenda, a => Assert.StartsWith(ProtectedPrefix, a.ReasonProtected, StringComparison.Ordinal));
        }

        var records = all.SelectMany(d => d.ClinicalRecords).ToList();
        Assert.Contains(records, r => r.Status == ClinicalRecordStatus.Draft);
        Assert.Contains(records, r => r.Status == ClinicalRecordStatus.Finalized);
        Assert.Contains(records, r => r.AppointmentId is null);
        Assert.Contains(records, r => r.NextSessionNotesProtected is not null);
        Assert.NotEmpty(all.SelectMany(d => d.Addenda));

        // O texto sintético não traz nome de paciente nem de profissional.
        var names = all.SelectMany(d => d.Patients).Select(p => p.FullName)
            .Concat(DemoCatalog.Organizations.SelectMany(o => o.Members).Select(m => m.FullName))
            .ToList();
        var texts = records.Select(r => Unprotect(r.ContentProtected)).ToList();
        Assert.DoesNotContain(texts, t => names.Any(n => t.Contains(n, StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public void Convites_cobrem_os_estados_e_respeitam_as_regras_do_convite()
    {
        var (all, users) = Generate(Reference);
        var invitations = all.SelectMany(d => d.Invitations).ToList();

        foreach (var status in Enum.GetValues<InvitationStatus>())
        {
            Assert.Contains(invitations, i => i.StatusAt(Reference) == status);
        }

        foreach (var data in all)
        {
            var members = data.Memberships.Select(m => m.UserId).ToHashSet();
            var managers = data.Memberships.Where(m => m.HasRole(OrganizationRole.Owner) || m.HasRole(OrganizationRole.ClinicAdmin)).Select(m => m.UserId).ToHashSet();

            Assert.All(data.Invitations, i => Assert.Contains(i.CreatedByUserId, managers));
            Assert.All(data.Invitations, i => Assert.Equal(64, i.TokenHash.Length));
            Assert.All(data.Invitations.Where(i => i.AcceptedUserId is not null), i => Assert.Contains(i.AcceptedUserId!.Value, members));
            Assert.All(data.Invitations.Where(i => i.AcceptedUserId is not null), i => Assert.Equal(users[i.Email], i.AcceptedUserId));

            // No máximo um convite em aberto por e-mail, e nunca para quem já é membro.
            var open = data.Invitations.Where(i => i.StatusAt(Reference) == InvitationStatus.Pending).ToList();
            Assert.Equal(open.Count, open.Select(i => i.Email).Distinct().Count());
            Assert.DoesNotContain(open, i => users.ContainsKey(i.Email) && members.Contains(users[i.Email]));
        }

        Assert.Equal(invitations.Count, invitations.Select(i => i.TokenHash).Distinct().Count());
    }

    private static (List<DemoOrganizationData> Data, Dictionary<string, Guid> Users) Generate(DateTime now)
    {
        var users = DemoCatalog.Organizations.SelectMany(o => o.Members).Select(m => m.Email).Distinct()
            .ToDictionary(e => e, _ => Guid.CreateVersion7(), StringComparer.OrdinalIgnoreCase);
        var generator = new DemoDataGenerator(now, Protect, []);
        return (DemoCatalog.Organizations.Select(spec => generator.Generate(spec, e => users[e])).ToList(), users);
    }

    private static string Protect(string value) => ProtectedPrefix + Convert.ToBase64String(Encoding.UTF8.GetBytes(value));

    private static string Unprotect(string value) => Encoding.UTF8.GetString(Convert.FromBase64String(value[ProtectedPrefix.Length..]));

    private static void AssertNoOverlap(IEnumerable<Appointment> appointments)
    {
        var ordered = appointments.OrderBy(a => a.StartsAtUtc).ToList();
        for (var i = 1; i < ordered.Count; i++)
        {
            Assert.True(ordered[i].StartsAtUtc >= ordered[i - 1].EndsAtUtc,
                $"Sobreposição: {ordered[i - 1].StartsAtUtc:O} e {ordered[i].StartsAtUtc:O}");
        }
    }

    private static string Fingerprint(List<DemoOrganizationData> all)
    {
        var builder = new StringBuilder();
        foreach (var data in all)
        {
            builder.AppendLine(data.Organization.Name);
            foreach (var p in data.Patients)
            {
                builder.Append(p.FullName).Append('|').Append(p.Phone).Append('|').Append(p.Email).Append('|').Append(p.Status).AppendLine();
            }

            foreach (var a in data.Appointments)
            {
                builder.Append(a.StartsAtUtc.ToString("O", System.Globalization.CultureInfo.InvariantCulture)).Append('|').Append(a.Status).Append('|').Append(a.Price).AppendLine();
            }

            foreach (var c in data.Charges)
            {
                builder.Append(c.Amount).Append('|').Append(c.PaidAmount).Append('|').Append(c.Status).Append('|').Append(c.DueDate).AppendLine();
            }

            builder.Append(data.ClinicalRecords.Count).Append('|').Append(data.Invitations.Count).AppendLine();
        }

        return builder.ToString();
    }
}
