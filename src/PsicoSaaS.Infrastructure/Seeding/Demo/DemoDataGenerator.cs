using System.Globalization;
using PsicoSaaS.Application.Common;
using PsicoSaaS.Domain.Entities;
using PsicoSaaS.Domain.Enums;
using PsicoSaaS.Infrastructure.Team;

namespace PsicoSaaS.Infrastructure.Seeding.Demo;

/// <summary>Entidades de uma organização da massa de demonstração, prontas para gravar.</summary>
internal sealed class DemoOrganizationData(DemoOrganizationSpec spec, Organization organization)
{
    public DemoOrganizationSpec Spec { get; } = spec;

    public Organization Organization { get; } = organization;

    public List<OrganizationMembership> Memberships { get; } = [];

    public List<OrganizationUnit> Units { get; } = [];

    public List<OrganizationInvitation> Invitations { get; } = [];

    public List<Patient> Patients { get; } = [];

    public List<PatientProfessionalAssignment> Assignments { get; } = [];

    public List<Appointment> Appointments { get; } = [];

    public List<ClinicalRecord> ClinicalRecords { get; } = [];

    public List<ClinicalRecordAddendum> Addenda { get; } = [];

    public List<Charge> Charges { get; } = [];

    public List<Payment> Payments { get; } = [];
}

/// <summary>
/// Gera a massa de demonstração com as regras do domínio (ADR-035). Determinístico: a mesma data
/// de referência produz os mesmos nomes, horários, situações e valores (só os IDs, que são UUID v7,
/// mudam). As organizações devem ser geradas sempre todas e na ordem do catálogo: nomes, telefones e
/// a agenda de quem atende em duas organizações são únicos no conjunto todo.
/// </summary>
/// <remarks>
/// Regras que os serviços aplicam e o gerador respeita (conferidas nos testes): paciente ativo e com
/// vínculo ativo para consultas em aberto; profissional com papel Psychologist; nenhuma sobreposição na
/// agenda do profissional (nem entre organizações) nem do paciente; cobrança nunca para consulta
/// cancelada (exceto a que foi cancelada ou estornada junto com ela) e no máximo uma por consulta;
/// pagamento sem data futura e dentro do saldo; registro clínico só do psicólogo da consulta, no máximo
/// um por consulta e nunca para cancelada ou falta.
/// </remarks>
internal sealed class DemoDataGenerator
{
    public const int Seed = 35_2026;
    public const int PastDays = 182;
    public const int FutureDays = 60;

    private const string RescheduledNote = "Remarcada a pedido do paciente.";

    private static readonly Profile[] GuaranteedProfiles =
    [
        Profile.AwaitingFirst, Profile.LongTerm, Profile.FewNoReturn, Profile.Ended,
        Profile.SingleWithReturn, Profile.Ongoing, Profile.NoAppointments, Profile.Unassigned,
    ];

    private readonly DateTime _now;
    private readonly DateOnly _today;
    private readonly Func<string, string> _protect;
    private readonly Dictionary<Guid, List<(DateTime Start, DateTime End)>> _professionalBusy = [];
    private readonly HashSet<string> _usedNames = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _usedEmails = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="nowUtc">Instante de referência (a agenda é distribuída em torno dele).</param>
    /// <param name="protect">Proteção do texto clínico (o <c>IClinicalDataProtector</c> da aplicação).</param>
    /// <param name="existingBusy">Horários já ocupados no banco pelos profissionais da demonstração.</param>
    public DemoDataGenerator(DateTime nowUtc, Func<string, string> protect, IEnumerable<(Guid ProfessionalUserId, DateTime StartsAtUtc, DateTime EndsAtUtc)> existingBusy)
    {
        ArgumentNullException.ThrowIfNull(protect);
        ArgumentNullException.ThrowIfNull(existingBusy);
        _now = DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc);
        _today = BusinessCalendar.ToLocalDate(_now);
        _protect = protect;

        foreach (var (professional, start, end) in existingBusy)
        {
            Busy(professional).Add((start, end));
        }

        foreach (var name in DemoCatalog.ReservedPatientNames.Concat(DemoCatalog.Organizations.SelectMany(o => o.Members).Select(m => m.FullName)))
        {
            _usedNames.Add(name);
        }
    }

    public static DateTime OrganizationCreatedAt(DemoOrganizationSpec spec, DateTime nowUtc) =>
        LocalToUtc(BusinessCalendar.ToLocalDate(nowUtc).AddMonths(-spec.MonthsActive), 9);

    public static DateTime MemberJoinedAt(DemoOrganizationSpec spec, DemoMember member, DateTime nowUtc) =>
        OrganizationCreatedAt(spec, nowUtc).AddDays(member.JoinedAfterDays);

    public DemoOrganizationData Generate(DemoOrganizationSpec spec, Func<string, Guid> userIdByEmail)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(userIdByEmail);

        var rng = new Random(Seed + (spec.Index * 7919));
        var createdAt = OrganizationCreatedAt(spec, _now);
        var organization = new Organization(spec.Name, spec.Type, createdAt);
        organization.UpdateSettings(spec.Name, spec.PaymentInstructions);
        var data = new DemoOrganizationData(spec, organization);

        var staff = spec.Members.Select(m => new Staff(m, userIdByEmail(m.Email), MemberJoinedAt(spec, m, _now))).ToList();
        foreach (var member in staff)
        {
            data.Memberships.Add(new OrganizationMembership(organization.Id, member.UserId, member.Member.Roles, member.JoinedAt));
        }

        AddUnits(spec, data);
        AddInvitations(spec, data, staff, rng);

        var context = new OrgContext(spec, data, staff, rng);
        for (var i = 0; i < spec.PatientCount; i++)
        {
            AddPatient(context, i);
        }

        return data;
    }

    private static void AddUnits(DemoOrganizationSpec spec, DemoOrganizationData data)
    {
        foreach (var unit in spec.Units)
        {
            var entity = new OrganizationUnit(data.Organization.Id, unit.Name, unit.Address);
            if (!unit.IsActive)
            {
                entity.Update(unit.Name, unit.Address, isActive: false);
            }

            data.Units.Add(entity);
        }
    }

    private void AddInvitations(DemoOrganizationSpec spec, DemoOrganizationData data, List<Staff> staff, Random rng)
    {
        var managers = staff.Where(s => s.Member.Roles.Any(r => r is OrganizationRole.Owner or OrganizationRole.ClinicAdmin)).ToList();
        var organizationId = data.Organization.Id;

        foreach (var member in staff.Where(s => s.Member.ViaInvitation))
        {
            var inviter = managers.Where(m => m.JoinedAt < member.JoinedAt).Select(m => m.UserId).LastOrDefault(managers[0].UserId);
            var created = member.JoinedAt.AddDays(-rng.Next(1, 5)).AddHours(-rng.Next(0, 6));
            var invitation = NewInvitation(organizationId, member.Member.Email, member.Member.FullName, member.Member.Roles, inviter, created);
            invitation.Accept(member.UserId, member.JoinedAt);
            data.Invitations.Add(invitation);
        }

        var current = managers.OrderBy(m => m.JoinedAt).Last().UserId;
        foreach (var invite in spec.Invitations)
        {
            switch (invite.State)
            {
                case DemoInvitationState.Pending:
                    data.Invitations.Add(NewInvitation(organizationId, invite.Email, invite.FullName, invite.Roles, current, _now.AddDays(-rng.Next(1, 5)).AddHours(-rng.Next(1, 8))));
                    break;
                case DemoInvitationState.Expired:
                    data.Invitations.Add(NewInvitation(organizationId, invite.Email, invite.FullName, invite.Roles, current, _now.AddDays(-rng.Next(20, 70))));
                    break;
                case DemoInvitationState.Revoked:
                    var revoked = NewInvitation(organizationId, invite.Email, invite.FullName, invite.Roles, current, _now.AddDays(-rng.Next(10, 40)));
                    revoked.Revoke(revoked.CreatedAtUtc.AddDays(rng.Next(1, 4)));
                    data.Invitations.Add(revoked);
                    break;
                case DemoInvitationState.Resent:
                    var first = NewInvitation(organizationId, invite.Email, invite.FullName, invite.Roles, current, _now.AddDays(-6));
                    var resentAt = _now.AddDays(-2);
                    first.Revoke(resentAt);
                    data.Invitations.Add(first);
                    data.Invitations.Add(NewInvitation(organizationId, invite.Email, invite.FullName, invite.Roles, current, resentAt));
                    break;
                default:
                    throw new InvalidOperationException($"Estado de convite desconhecido: {invite.State}.");
            }
        }
    }

    /// <summary>Token aleatório descartado: no banco fica só o hash, como no convite real; nenhum e-mail é enviado.</summary>
    private static OrganizationInvitation NewInvitation(Guid organizationId, string email, string fullName, IEnumerable<OrganizationRole> roles, Guid inviter, DateTime created) =>
        new(organizationId, email, fullName, roles, InvitationTokens.Hash(InvitationTokens.Generate()), inviter, created, created.AddDays(7));

    private void AddPatient(OrgContext ctx, int index)
    {
        var rng = ctx.Rng;

        // Os primeiros pacientes de cada organização cobrem todas as situações da lista; os demais são sorteados.
        var guaranteed = index < GuaranteedProfiles.Length;
        var profile = guaranteed ? GuaranteedProfiles[index] : PickProfile(rng);
        var professional = ctx.PickProfessional();
        var plan = PlanSessions(ctx, profile, professional, guaranteed);

        var person = NewPerson(ctx, index);
        var firstSession = plan.Dates.Count > 0 ? plan.Dates[0] : (DateOnly?)null;
        var patientCreated = firstSession is { } first
            ? Min(LocalToUtc(first.AddDays(-rng.Next(2, 13)), rng.Next(9, 19), rng.Next(0, 4) * 15), _now.AddHours(-2))
            : _now.AddDays(-rng.Next(1, profile == Profile.Unassigned ? 90 : 240)).AddHours(-rng.Next(1, 8));
        patientCreated = Max(patientCreated, professional.JoinedAt.AddHours(1));

        var patient = new Patient(ctx.Data.Organization.Id, person, patientCreated);
        ctx.Data.Patients.Add(patient);

        if (profile == Profile.Unassigned)
        {
            return;
        }

        var assignment = new PatientProfessionalAssignment(ctx.Data.Organization.Id, patient.Id, professional.UserId, patientCreated);
        ctx.Data.Assignments.Add(assignment);

        var patientState = new PatientState(
            patient,
            professional,
            DemoClinicalTexts.Themes[rng.Next(DemoClinicalTexts.Themes.Count)],
            PickPayer(rng),
            PickMethod(rng),
            OnlinePreference: rng.Next(100) < professional.Practice.OnlinePercent,
            SocialPrice: rng.Next(100) < 10,
            plan.Rhythm);

        var appointments = AddAppointments(ctx, patientState, plan);
        AddClinicalRecords(ctx, patientState, appointments, plan.EndsWithClosing);
        AddCharges(ctx, patientState, appointments);

        if (plan.Inactive)
        {
            var lastSession = appointments.Count > 0 ? appointments[^1].Appointment.EndsAtUtc : patientCreated;
            var inactivatedAt = Min(lastSession.AddDays(rng.Next(3, 21)), _now.AddHours(-1));
            patient.Update(person, PatientStatus.Inactive, inactivatedAt);
            if (rng.Next(100) < 60)
            {
                assignment.End(inactivatedAt);
            }
        }
    }

    private SessionPlan PlanSessions(OrgContext ctx, Profile profile, Staff professional, bool guaranteed)
    {
        var rng = ctx.Rng;
        var windowStart = Max(_today.AddDays(-PastDays), BusinessCalendar.ToLocalDate(professional.JoinedAt).AddDays(7));
        var rhythm = rng.Next(100) < 35 || (guaranteed && profile == Profile.LongTerm) ? 7 : 14;

        // Dias corridos a partir de "hoje" (negativo = passado).
        DateOnly Day(int offset) => _today.AddDays(offset);
        DateOnly Clamp(DateOnly date) => date < windowStart ? windowStart : date;

        return profile switch
        {
            Profile.LongTerm => Series(ctx, professional, Clamp(windowStart.AddDays(rng.Next(20, 80))),
                Day(rhythm == 7 ? rng.Next(21, 56) : rng.Next(35, FutureDays)), rhythm, maxSessions: int.MaxValue),
            Profile.Ongoing => Series(ctx, professional, Clamp(Day(-rng.Next(21, 60))), Day(rng.Next(14, 42)), rhythm, int.MaxValue),
            Profile.Ended => Series(ctx, professional, Clamp(windowStart.AddDays(rng.Next(0, 80))), Day(-14), rhythm, rng.Next(3, 8))
                with { Inactive = rng.Next(100) < 65 || guaranteed, EndsWithClosing = rng.Next(100) < 70 },
            Profile.FewNoReturn => Series(ctx, professional, Clamp(Day(-rng.Next(30, 170))), Day(-10), rhythm, rng.Next(1, 4)),
            Profile.AwaitingFirst => Series(ctx, professional, Day(rng.Next(1, 22)), Day(FutureDays), 7, 1),
            Profile.SingleWithReturn => Explicit(professional, Clamp(Day(-rng.Next(7, 26))), Day(rng.Next(1, 15)), rhythm),
            Profile.Monthly => Series(ctx, professional, Clamp(windowStart.AddDays(rng.Next(30, 90))), Day(rng.Next(20, FutureDays)), 28, int.MaxValue),
            _ => new SessionPlan([], 0, -1, Inactive: false, EndsWithClosing: false),
        };
    }

    private static SessionPlan Series(OrgContext ctx, Staff professional, DateOnly start, DateOnly end, int rhythm, int maxSessions)
    {
        var rng = ctx.Rng;
        var days = professional.Practice.Days.Select(d => d - '0').ToArray();
        var weekday = days[rng.Next(days.Length)];
        var hour = professional.PickHour(rng);

        var first = start;
        while (IsoDay(first) != weekday)
        {
            first = first.AddDays(1);
        }

        var dates = new List<DateOnly>();
        for (var date = first; date <= end && dates.Count < maxSessions; date = date.AddDays(rhythm))
        {
            if (!IsHoliday(date))
            {
                dates.Add(date);
            }
        }

        return new SessionPlan(dates, rhythm, hour, Inactive: false, EndsWithClosing: false);
    }

    private static SessionPlan Explicit(Staff professional, DateOnly first, DateOnly second, int rhythm)
    {
        var days = professional.Practice.Days.Select(d => d - '0').ToHashSet();
        static DateOnly Next(DateOnly date, HashSet<int> days)
        {
            while (!days.Contains(IsoDay(date)))
            {
                date = date.AddDays(1);
            }

            return date;
        }

        var firstDate = Next(first, days);
        var secondDate = Next(second, days);
        if (secondDate <= firstDate)
        {
            secondDate = Next(firstDate.AddDays(7), days);
        }

        return new SessionPlan([firstDate, secondDate], rhythm, -1, Inactive: false, EndsWithClosing: false);
    }

    private List<GeneratedAppointment> AddAppointments(OrgContext ctx, PatientState state, SessionPlan plan)
    {
        var rng = ctx.Rng;
        var result = new List<GeneratedAppointment>();
        var patientBusy = new List<(DateTime Start, DateTime End)>();
        var practice = state.Professional.Practice;
        var preferredHour = plan.PreferredHour >= 0 ? plan.PreferredHour : state.Professional.PickHour(rng);

        foreach (var date in plan.Dates)
        {
            if (IsHoliday(date) || !practice.Days.Contains((char)('0' + IsoDay(date)), StringComparison.Ordinal))
            {
                continue;
            }

            var slot = FindSlot(state.Professional, patientBusy, date, preferredHour);
            if (slot is not { } start)
            {
                continue;
            }

            var end = start.AddMinutes(practice.DurationMinutes);
            Busy(state.Professional.UserId).Add((start, end));
            patientBusy.Add((start, end));
            result.Add(CreateAppointment(ctx, state, start, end, isFirst: result.Count == 0));
        }

        return result;
    }

    private DateTime? FindSlot(Staff professional, List<(DateTime Start, DateTime End)> patientBusy, DateOnly date, int preferredHour)
    {
        var hours = professional.Hours.OrderBy(h => Math.Abs(h - preferredHour)).ThenBy(h => h);
        foreach (var hour in hours)
        {
            var start = LocalToUtc(date, hour);
            var end = start.AddMinutes(professional.Practice.DurationMinutes);
            if (!Overlaps(Busy(professional.UserId), start, end) && !Overlaps(patientBusy, start, end))
            {
                return start;
            }
        }

        return null;
    }

    private GeneratedAppointment CreateAppointment(OrgContext ctx, PatientState state, DateTime start, DateTime end, bool isFirst)
    {
        var rng = ctx.Rng;
        var practice = state.Professional.Practice;
        var modality = (rng.Next(100) < 80) == state.OnlinePreference ? AppointmentModality.Online : AppointmentModality.InPerson;
        var price = state.SocialPrice ? decimal.Round(practice.Price * 0.6m / 10m, 0) * 10m : practice.Price;
        var unitId = modality == AppointmentModality.InPerson ? ctx.UnitFor(state.Professional, BusinessCalendar.ToLocalDate(start), _today) : null;

        var created = Min(Max(start.AddDays(-rng.Next(2, 21)).AddHours(-rng.Next(0, 8)), state.Patient.CreatedAtUtc.AddMinutes(5)), _now.AddMinutes(-5));
        var creator = ctx.Receptionist is { } receptionist && rng.Next(100) < 60 ? receptionist : state.Professional.UserId;
        var notes = isFirst && rng.Next(100) < 50 ? "Primeira consulta." : null;

        Appointment appointment;
        var rescheduled = rng.Next(100) < 5 && created < Min(start, _now).AddHours(-2);
        if (rescheduled)
        {
            // Remarcação real: a consulta nasce em outro horário (um ou dois dias antes ou depois) e é movida.
            var original = start.AddDays(rng.Next(2) == 0 ? -1 : 2);
            appointment = new Appointment(ctx.Data.Organization.Id, state.Patient.Id, creator,
                new AppointmentSchedule(state.Professional.UserId, original, practice.DurationMinutes, modality, price, notes, unitId), created);
            var rescheduledAt = Between(rng, created, Min(Min(start, original), _now));
            appointment.Reschedule(new AppointmentSchedule(state.Professional.UserId, start, practice.DurationMinutes, modality, price,
                notes is null ? RescheduledNote : $"{notes} {RescheduledNote}", unitId), rescheduledAt);
        }
        else
        {
            appointment = new Appointment(ctx.Data.Organization.Id, state.Patient.Id, creator,
                new AppointmentSchedule(state.Professional.UserId, start, practice.DurationMinutes, modality, price, notes, unitId), created);
        }

        DateTime? closedAt = null;
        if (end <= _now)
        {
            var isToday = BusinessCalendar.ToLocalDate(start) == _today;
            var roll = rng.Next(100);
            if (isToday && roll < 30)
            {
                appointment.Confirm(Between(rng, created, start));
            }
            else if (roll < 9)
            {
                closedAt = Between(rng, created, start.AddHours(-1));
                appointment.Cancel(DemoCatalog.CancellationReasons[rng.Next(DemoCatalog.CancellationReasons.Count)], closedAt.Value);
            }
            else if (roll < 15)
            {
                closedAt = Min(start.AddMinutes(rng.Next(20, 60)), _now);
                appointment.MarkNoShow(closedAt.Value);
            }
            else
            {
                if (rng.Next(100) < 60)
                {
                    appointment.Confirm(Between(rng, created, start));
                }

                closedAt = Min(end.AddMinutes(rng.Next(0, 90)), _now);
                appointment.Complete(closedAt.Value);
            }
        }
        else if (start <= _now)
        {
            appointment.Confirm(Between(rng, created, start));
        }
        else
        {
            var daysAhead = (start - _now).TotalDays;
            var roll = rng.Next(100);
            if (roll < 5)
            {
                closedAt = Between(rng, created, _now);
                appointment.Cancel(DemoCatalog.CancellationReasons[rng.Next(DemoCatalog.CancellationReasons.Count)], closedAt.Value);
            }
            else if (roll < (daysAhead <= 3 ? 75 : daysAhead <= 7 ? 40 : 10) + 5)
            {
                appointment.Confirm(Between(rng, created, _now));
            }
        }

        ctx.Data.Appointments.Add(appointment);
        return new GeneratedAppointment(appointment, closedAt);
    }

    private void AddClinicalRecords(OrgContext ctx, PatientState state, List<GeneratedAppointment> appointments, bool endsWithClosing)
    {
        var rng = ctx.Rng;
        var organizationId = ctx.Data.Organization.Id;
        var author = state.Professional.UserId;
        var frequency = state.Rhythm switch { 7 => "semanal", 14 => "quinzenal", _ => "mensal" };
        var completed = appointments.Where(a => a.Appointment.Status == AppointmentStatus.Completed).ToList();

        for (var i = 0; i < completed.Count; i++)
        {
            var (appointment, completedAt) = completed[i];
            var ageDays = (_now - appointment.StartsAtUtc).TotalDays;
            if (rng.Next(100) >= (ageDays <= 7 ? 50 : 63))
            {
                continue;
            }

            var isLast = i == completed.Count - 1;
            var text = i == 0 ? DemoClinicalTexts.First(rng, state.Theme, frequency)
                : isLast && endsWithClosing ? DemoClinicalTexts.Closing(rng, state.Theme, i + 1)
                : DemoClinicalTexts.FollowUp(rng, state.Theme, i + 1);
            var next = !(isLast && endsWithClosing) && rng.Next(100) < 45 ? _protect(DemoClinicalTexts.NextSessionNotes(rng)) : null;
            var created = Min(completedAt!.Value.AddMinutes(rng.Next(5, 240)), _now);

            var record = new ClinicalRecord(organizationId, state.Patient.Id, appointment.Id, author, _protect(text), created, next);
            ctx.Data.ClinicalRecords.Add(record);

            var isDraft = rng.Next(1000) < (ageDays <= 10 ? 350 : 15);
            if (isDraft)
            {
                continue;
            }

            var finalizedAt = Min(created.AddMinutes(rng.Next(0, 2880)), _now);
            record.Finalize(finalizedAt);

            if (rng.Next(100) < 3)
            {
                var addendumAt = finalizedAt.AddDays(rng.Next(1, 11));
                if (addendumAt < _now)
                {
                    ctx.Data.Addenda.Add(record.AddAddendum(author, _protect(DemoClinicalTexts.AddendumContent(rng)), _protect(DemoClinicalTexts.AddendumReason(rng)), addendumAt));
                }
            }
        }

        // Registro avulso (sem consulta), para parte dos pacientes em acompanhamento.
        if (completed.Count >= 3 && rng.Next(100) < 8)
        {
            var between = completed[^2].ClosedAt!.Value.AddDays(2);
            if (between < _now)
            {
                var standalone = new ClinicalRecord(organizationId, state.Patient.Id, null, author, _protect(DemoClinicalTexts.Standalone(rng)), between);
                standalone.Finalize(Min(between.AddMinutes(30), _now));
                ctx.Data.ClinicalRecords.Add(standalone);
            }
        }
    }

    private void AddCharges(OrgContext ctx, PatientState state, List<GeneratedAppointment> appointments)
    {
        var rng = ctx.Rng;
        foreach (var (appointment, closedAt) in appointments)
        {
            var sessionDate = BusinessCalendar.ToLocalDate(appointment.StartsAtUtc);
            switch (appointment.Status)
            {
                case AppointmentStatus.Completed:
                    var recent = (_now - appointment.StartsAtUtc).TotalDays <= 10;
                    if (rng.Next(100) < (recent ? 50 : 80))
                    {
                        var charge = NewCharge(ctx, appointment, sessionDate, Min(closedAt!.Value.AddHours(rng.Next(0, 48)), _now),
                            adjusted: rng.Next(100) < 3);
                        if (rng.Next(100) < 1)
                        {
                            charge.Cancel("Sessão de cortesia: cobrança cancelada pela administração.", Min(charge.CreatedAtUtc.AddDays(1), _now));
                        }
                        else
                        {
                            Pay(ctx, state, charge, sessionDate);
                            if (charge.HasActivePayments && rng.Next(1000) < 8)
                            {
                                charge.Refund("Estorno simulado: pagamento lançado em duplicidade.", _now.AddMinutes(-rng.Next(60, 600)));
                            }
                        }
                    }

                    break;

                case AppointmentStatus.NoShow when ctx.Data.Spec.ChargesNoShow && rng.Next(100) < 90:
                    var noShowCharge = NewCharge(ctx, appointment, sessionDate, Min(closedAt!.Value.AddHours(rng.Next(1, 30)), _now),
                        description: "Falta em " + sessionDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture));
                    Pay(ctx, state, noShowCharge, sessionDate);
                    break;

                case AppointmentStatus.Cancelled:
                    var roll = rng.Next(1000);
                    if (roll < 140)
                    {
                        // Cobrança gerada antes do cancelamento: cancelada junto com a consulta (regra do serviço de agenda).
                        var cancelledAt = closedAt!.Value;
                        var prebilled = NewCharge(ctx, appointment, sessionDate, Between(rng, appointment.CreatedAtUtc, cancelledAt));
                        if (roll < 25 && prebilled.CreatedAtUtc < cancelledAt.AddHours(-2))
                        {
                            // Pagamento antecipado: o financeiro estorna antes de a consulta ser cancelada.
                            var paidAt = Between(rng, prebilled.CreatedAtUtc, cancelledAt.AddHours(-1));
                            RegisterPayment(ctx, prebilled, prebilled.Amount, state.PreferredMethod, BusinessCalendar.ToLocalDate(paidAt), paidAt);
                            prebilled.Refund("Estorno simulado: sessão desmarcada com antecedência, valor devolvido.", cancelledAt.AddMinutes(-30));
                        }
                        else
                        {
                            prebilled.Cancel(Charge.CancelledWithAppointmentReason, cancelledAt);
                        }
                    }

                    break;

                case AppointmentStatus.Scheduled or AppointmentStatus.Confirmed:
                    var chance = appointment.Status == AppointmentStatus.Confirmed ? 30 : 8;
                    if (rng.Next(100) < chance)
                    {
                        var advance = NewCharge(ctx, appointment, sessionDate, Between(rng, appointment.CreatedAtUtc, _now));
                        if (rng.Next(100) < 25)
                        {
                            var paidAt = Between(rng, advance.CreatedAtUtc, _now);
                            RegisterPayment(ctx, advance, advance.Amount, state.PreferredMethod, BusinessCalendar.ToLocalDate(paidAt), paidAt);
                        }
                    }

                    break;
            }
        }
    }

    private static Charge NewCharge(OrgContext ctx, Appointment appointment, DateOnly sessionDate, DateTime created, bool adjusted = false, string? description = null)
    {
        var dueDate = ctx.Data.Spec.DueDateRule switch
        {
            DemoDueDateRule.SevenDaysAfter => sessionDate.AddDays(7),
            DemoDueDateRule.TenthOfNextMonth => new DateOnly(sessionDate.Year, sessionDate.Month, 10).AddMonths(1),
            _ => sessionDate,
        };
        var amount = adjusted ? appointment.Price - 20m : appointment.Price;
        var text = description ?? (adjusted ? $"{Charge.DefaultDescription(sessionDate)} (valor ajustado)" : Charge.DefaultDescription(sessionDate));

        var charge = new Charge(ctx.Data.Organization.Id, appointment.Id, appointment.PatientId, amount, dueDate, text, ctx.FinanceUser, created);
        ctx.Data.Charges.Add(charge);
        return charge;
    }

    /// <summary>Pagamentos manuais conforme o perfil de pagamento do paciente (nunca com data futura).</summary>
    private void Pay(OrgContext ctx, PatientState state, Charge charge, DateOnly sessionDate)
    {
        var rng = ctx.Rng;
        var createdDate = BusinessCalendar.ToLocalDate(charge.CreatedAtUtc);
        var payer = state.Payer == Payer.Defaulter && rng.Next(100) < 70 ? Payer.Never : state.Payer;
        var recentlyBilled = (_today.DayNumber - createdDate.DayNumber) <= 3;

        switch (payer)
        {
            case Payer.Punctual when !recentlyBilled || rng.Next(100) < 50:
                TryPay(ctx, charge, charge.Amount, sessionDate.AddDays(rng.Next(0, 3)), state.PreferredMethod, rng);
                break;
            case Payer.Late or Payer.Defaulter:
                TryPay(ctx, charge, charge.Amount, charge.DueDate.AddDays(rng.Next(5, 46)), state.PreferredMethod, rng);
                break;
            case Payer.Partial:
                var half = decimal.Round(charge.Amount / 2m, 2);
                if (TryPay(ctx, charge, half, sessionDate.AddDays(rng.Next(0, 4)), state.PreferredMethod, rng, "Pagamento de parte do valor.")
                    && rng.Next(100) < 50)
                {
                    TryPay(ctx, charge, charge.Amount - half, charge.DueDate.AddDays(rng.Next(5, 26)), state.PreferredMethod, rng, "Restante do valor.");
                }

                break;
        }
    }

    private bool TryPay(OrgContext ctx, Charge charge, decimal amount, DateOnly paidOn, PaymentMethod preferred, Random rng, string? notes = null)
    {
        var earliest = BusinessCalendar.ToLocalDate(charge.CreatedAtUtc);
        if (paidOn < earliest)
        {
            paidOn = earliest;
        }

        if (paidOn > _today || amount <= 0 || amount > charge.Balance)
        {
            return false;
        }

        var method = rng.Next(100) < 75 ? preferred : PickMethod(rng);
        var recordedAt = Min(Max(LocalToUtc(paidOn, rng.Next(9, 20), rng.Next(0, 60)), charge.CreatedAtUtc.AddMinutes(1)), _now);
        RegisterPayment(ctx, charge, amount, method, paidOn, recordedAt, notes);
        return true;
    }

    private static void RegisterPayment(OrgContext ctx, Charge charge, decimal amount, PaymentMethod method, DateOnly paidOn, DateTime recordedAt, string? notes = null) =>
        ctx.Data.Payments.Add(charge.RegisterPayment(amount, method, paidOn, notes, ctx.FinanceUser, recordedAt));

    private PatientData NewPerson(OrgContext ctx, int index)
    {
        var rng = ctx.Rng;
        string fullName;
        string firstName;
        string lastName;
        do
        {
            var female = rng.Next(100) < 58;
            var firstNames = female ? DemoCatalog.FemaleFirstNames : DemoCatalog.MaleFirstNames;
            firstName = firstNames[rng.Next(firstNames.Count)];
            lastName = DemoCatalog.Surnames[rng.Next(DemoCatalog.Surnames.Count)];
            var middle = rng.Next(100) < 45 ? DemoCatalog.Surnames[rng.Next(DemoCatalog.Surnames.Count)] + " " : string.Empty;
            fullName = $"{firstName} {middle}{lastName}";
        }
        while (!_usedNames.Add(fullName) || fullName.Split(' ').Distinct().Count() != fullName.Split(' ').Length);

        var age = PickAge(rng);
        DateOnly? birthDate = rng.Next(100) < 4 ? null : _today.AddYears(-age).AddDays(-rng.Next(1, 365));
        var phone = $"{ctx.Data.Spec.AreaCode}97{ctx.Data.Spec.Index:D2}{index:D5}";

        string? email = null;
        if (rng.Next(100) < 88)
        {
            var domain = rng.Next(2) == 0 ? "example.com" : "example.test";
            var baseName = $"{DemoCatalog.Slug(firstName.Split(' ')[0])}.{DemoCatalog.Slug(lastName)}";
            email = $"{baseName}@{domain}";
            for (var n = 2; !_usedEmails.Add(email); n++)
            {
                email = $"{baseName}{n}@{domain}";
            }
        }

        string? emergencyName = null;
        string? emergencyPhone = null;
        if (age < 18 || rng.Next(100) < 25)
        {
            var guardianFirst = rng.Next(2) == 0
                ? DemoCatalog.FemaleFirstNames[rng.Next(DemoCatalog.FemaleFirstNames.Count)]
                : DemoCatalog.MaleFirstNames[rng.Next(DemoCatalog.MaleFirstNames.Count)];
            emergencyName = age < 18 ? $"{guardianFirst} {lastName} (responsável)" : $"{guardianFirst} {DemoCatalog.Surnames[rng.Next(DemoCatalog.Surnames.Count)]}";
            emergencyPhone = $"{ctx.Data.Spec.AreaCode}96{ctx.Data.Spec.Index:D2}{index:D5}";
        }

        var notes = rng.Next(100) < 25 ? DemoCatalog.AdministrativeNotes[rng.Next(DemoCatalog.AdministrativeNotes.Count)] : null;
        return new PatientData(fullName, birthDate, phone, email, null, emergencyName, emergencyPhone,
            notes is null ? "Dados fictícios de demonstração." : $"{notes} Dados fictícios de demonstração.");
    }

    private static int PickAge(Random rng)
    {
        var roll = rng.Next(100);
        return roll switch
        {
            < 7 => rng.Next(7, 13),
            < 18 => rng.Next(13, 18),
            < 48 => rng.Next(18, 30),
            < 76 => rng.Next(30, 45),
            < 92 => rng.Next(45, 60),
            _ => rng.Next(60, 83),
        };
    }

    private static Profile PickProfile(Random rng)
    {
        var roll = rng.Next(100);
        return roll switch
        {
            < 5 => Profile.LongTerm,
            < 16 => Profile.Ongoing,
            < 30 => Profile.Ended,
            < 56 => Profile.FewNoReturn,
            < 66 => Profile.AwaitingFirst,
            < 74 => Profile.SingleWithReturn,
            < 81 => Profile.Monthly,
            < 92 => Profile.NoAppointments,
            _ => Profile.Unassigned,
        };
    }

    private static Payer PickPayer(Random rng)
    {
        var roll = rng.Next(100);
        return roll switch
        {
            < 48 => Payer.Punctual,
            < 73 => Payer.Late,
            < 83 => Payer.Partial,
            _ => Payer.Defaulter,
        };
    }

    private static PaymentMethod PickMethod(Random rng)
    {
        var roll = rng.Next(100);
        return roll switch
        {
            < 55 => PaymentMethod.Pix,
            < 70 => PaymentMethod.CreditCard,
            < 80 => PaymentMethod.DebitCard,
            < 90 => PaymentMethod.BankTransfer,
            < 98 => PaymentMethod.Cash,
            _ => PaymentMethod.Other,
        };
    }

    private List<(DateTime Start, DateTime End)> Busy(Guid professionalUserId)
    {
        if (!_professionalBusy.TryGetValue(professionalUserId, out var list))
        {
            list = [];
            _professionalBusy[professionalUserId] = list;
        }

        return list;
    }

    private static bool Overlaps(List<(DateTime Start, DateTime End)> busy, DateTime start, DateTime end) =>
        busy.Exists(b => b.Start < end && b.End > start);

    /// <summary>Recesso de fim de ano (24/12 a 01/01): sem atendimentos.</summary>
    private static bool IsHoliday(DateOnly date) =>
        (date.Month == 12 && date.Day >= 24) || (date.Month == 1 && date.Day == 1);

    /// <summary>1 = segunda ... 7 = domingo.</summary>
    private static int IsoDay(DateOnly date) => date.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)date.DayOfWeek;

    internal static DateTime LocalToUtc(DateOnly date, int hour, int minute = 0) =>
        TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(new TimeOnly(hour, minute)), BusinessCalendar.SaoPaulo);

    private static DateTime Between(Random rng, DateTime start, DateTime end) =>
        end <= start ? start : start.AddSeconds(rng.NextDouble() * (end - start).TotalSeconds);

    private static DateTime Min(DateTime a, DateTime b) => a <= b ? a : b;

    private static DateTime Max(DateTime a, DateTime b) => a >= b ? a : b;

    private static DateOnly Max(DateOnly a, DateOnly b) => a >= b ? a : b;

    private enum Profile
    {
        LongTerm,
        Ongoing,
        Ended,
        FewNoReturn,
        AwaitingFirst,
        SingleWithReturn,
        Monthly,
        NoAppointments,
        Unassigned,
    }

    private enum Payer
    {
        Punctual,
        Late,
        Partial,
        Defaulter,
        Never,
    }

    private sealed record SessionPlan(List<DateOnly> Dates, int Rhythm, int PreferredHour, bool Inactive, bool EndsWithClosing);

    private sealed record GeneratedAppointment(Appointment Appointment, DateTime? ClosedAt);

    private sealed record PatientState(
        Patient Patient,
        Staff Professional,
        string Theme,
        Payer Payer,
        PaymentMethod PreferredMethod,
        bool OnlinePreference,
        bool SocialPrice,
        int Rhythm);

    private sealed class Staff(DemoMember member, Guid userId, DateTime joinedAt)
    {
        public DemoMember Member { get; } = member;

        public Guid UserId { get; } = userId;

        public DateTime JoinedAt { get; } = joinedAt;

        public DemoPractice Practice => Member.Practice!;

        /// <summary>Horas cheias em que uma sessão inteira cabe na grade.</summary>
        public List<int> Hours { get; } = member.Practice is not { } practice
            ? []
            : Enumerable.Range(practice.StartHour, practice.EndHour - practice.StartHour)
                .Where(h => (h * 60) + practice.DurationMinutes <= practice.EndHour * 60)
                .ToList();

        public int PickHour(Random rng) => Hours[rng.Next(Hours.Count)];
    }

    private sealed class OrgContext
    {
        private readonly List<Staff> _psychologists;
        private readonly List<int> _weights;

        public OrgContext(DemoOrganizationSpec spec, DemoOrganizationData data, List<Staff> staff, Random rng)
        {
            Data = data;
            Rng = rng;
            _psychologists = staff.Where(s => s.Member.IsPsychologist).ToList();
            _weights = _psychologists.Select(p => p.Practice.Days.Length * p.Hours.Count).ToList();

            Guid? Find(params OrganizationRole[] roles) =>
                staff.FirstOrDefault(s => roles.Any(r => s.Member.Roles.Contains(r)))?.UserId;

            Receptionist = Find(OrganizationRole.Receptionist);
            FinanceUser = Find(OrganizationRole.Financial) ?? Find(OrganizationRole.ClinicAdmin) ?? staff.First(s => s.Member == spec.Owner).UserId;
        }

        public DemoOrganizationData Data { get; }

        public Random Rng { get; }

        public Guid? Receptionist { get; }

        /// <summary>Quem gera cobranças e lança pagamentos: Financeiro, senão administração, senão o proprietário.</summary>
        public Guid FinanceUser { get; }

        public Staff PickProfessional()
        {
            var roll = Rng.Next(_weights.Sum());
            for (var i = 0; i < _psychologists.Count; i++)
            {
                roll -= _weights[i];
                if (roll < 0)
                {
                    return _psychologists[i];
                }
            }

            return _psychologists[^1];
        }

        /// <summary>
        /// Unidade da consulta presencial: cada psicólogo tem uma unidade ativa de referência; consultas com
        /// mais de 90 dias de parte da equipe aconteceram na unidade hoje desativada (histórico preservado).
        /// </summary>
        public Guid? UnitFor(Staff professional, DateOnly date, DateOnly today)
        {
            if (Data.Units.Count == 0)
            {
                return null;
            }

            var index = _psychologists.IndexOf(professional);
            var inactive = Data.Units.FirstOrDefault(u => !u.IsActive);
            if (inactive is not null && index % 3 == 2 && date < today.AddDays(-90))
            {
                return inactive.Id;
            }

            var active = Data.Units.Where(u => u.IsActive).ToList();
            return active[index % active.Count].Id;
        }
    }
}
