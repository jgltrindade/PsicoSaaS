using PsicoSaaS.Application.Common;
using PsicoSaaS.Application.WhatsApp;
using PsicoSaaS.Domain.Entities;
using PsicoSaaS.Domain.Enums;
using PsicoSaaS.Domain.Exceptions;

namespace PsicoSaaS.Tests.Unit.UseCases;

/// <summary>Fase 2 da ADR-027: lembrete por WhatsApp e configurações testados sem MySQL.</summary>
public sealed class WhatsAppUseCasesTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 17, 15, 0, 0, TimeSpan.Zero);
    private static readonly Guid OrganizationId = Guid.NewGuid();

    private readonly FakeMessages _messages = new();
    private readonly FakeUnitOfWork _unitOfWork = new();
    private readonly FakeAudit _audit = new();
    private readonly FakeGateway _gateway;

    public WhatsAppUseCasesTests() => _gateway = new FakeGateway(_unitOfWork);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private WhatsAppUseCases UseCases(params OrganizationRole[] roles) => UseCasesAt(Now, roles);

    private WhatsAppUseCases UseCasesAt(DateTimeOffset now, params OrganizationRole[] roles) =>
        new(_messages, _messages, _gateway, _unitOfWork, new FakeTenant(OrganizationId, Guid.NewGuid(), roles), _audit, new FixedClock(now));

    private ChargeReminderSource Source(bool open = true, decimal balance = 150m, AppointmentStatus appointment = AppointmentStatus.Completed)
    {
        var source = new ChargeReminderSource(Guid.NewGuid(), Guid.NewGuid(), open, balance, new DateOnly(2026, 11, 20),
            new DateTime(2026, 11, 16, 13, 0, 0, DateTimeKind.Utc), appointment, "Camila Rocha", "21987650005", // telefone já normalizado (só dígitos) no cadastro
            "Clínica Bem-Estar (Demo)", "PIX: pix@exemplo.test");
        _messages.Sources.Add(source);
        return source;
    }

    [Fact]
    public async Task Only_finance_roles_send_or_list_reminders()
    {
        var useCases = UseCases(OrganizationRole.Receptionist);
        await Assert.ThrowsAsync<ForbiddenAccessException>(() => useCases.SendChargeReminderAsync(Source().ChargeId, Ct));
        await Assert.ThrowsAsync<ForbiddenAccessException>(() => useCases.ListAsync(new WhatsAppMessageQuery(), Ct));
        Assert.Empty(_messages.Messages);
    }

    [Fact]
    public async Task Closed_charges_and_cancelled_appointments_never_produce_a_message()
    {
        var useCases = UseCases(OrganizationRole.Financial);
        await Assert.ThrowsAsync<NotFoundException>(() => useCases.SendChargeReminderAsync(Guid.NewGuid(), Ct));
        await AssertCodeAsync("whatsapp.charge-closed", () => useCases.SendChargeReminderAsync(Source(open: false).ChargeId, Ct));
        await AssertCodeAsync("whatsapp.charge-closed", () => useCases.SendChargeReminderAsync(Source(balance: 0).ChargeId, Ct));
        await AssertCodeAsync("whatsapp.appointment-cancelled", () => useCases.SendChargeReminderAsync(Source(appointment: AppointmentStatus.Cancelled).ChargeId, Ct));

        Assert.Empty(_messages.Messages);
        Assert.Equal(0, _gateway.Calls);
    }

    [Fact]
    public async Task Demo_reminder_is_recorded_before_sending_with_administrative_content_only()
    {
        var source = Source();

        var message = await UseCases(OrganizationRole.Financial).SendChargeReminderAsync(source.ChargeId, Ct);

        Assert.Equal(1, _gateway.SavesBeforeSend); // a trilha existe mesmo que o envio falhe
        Assert.Equal(2, _unitOfWork.Saves);
        Assert.Equal(WhatsAppMessageStatus.Simulated, message.Status);
        Assert.Equal("5521987650005", message.ToPhone);
        Assert.Contains("Camila", message.Body, StringComparison.Ordinal);
        Assert.Contains("R$ 150,00", message.Body.Replace(' ', ' '), StringComparison.Ordinal);
        Assert.Contains("PIX: pix@exemplo.test", message.Body, StringComparison.Ordinal);
        Assert.Equal(["whatsapp.charge-reminder"], _audit.Actions);
    }

    [Theory]
    [InlineData(WhatsAppMessageStatus.Submitted, "wamid.123", null)]
    [InlineData(WhatsAppMessageStatus.Failed, null, "Modelo não aprovado")]
    public async Task Provider_result_is_stored_on_the_message(WhatsAppMessageStatus status, string? providerId, string? error)
    {
        _gateway.Result = new WhatsAppSendResult(status, providerId, error);

        var message = await UseCases(OrganizationRole.Owner).SendChargeReminderAsync(Source().ChargeId, Ct);

        Assert.Equal((status, providerId, error), (message.Status, message.ProviderMessageId, message.Error));
        Assert.Single(_messages.Messages);
    }

    [Fact]
    public async Task Settings_are_readable_by_members_and_editable_by_owner_or_admin()
    {
        var organization = new Organization("Clínica Antiga", OrganizationType.Clinic, Now.UtcDateTime);
        var store = new FakeOrganizations(organization);
        OrganizationSettingsUseCases Settings(params OrganizationRole[] roles) =>
            new(store, _gateway, new FakeSchedulingPolicy(false), _unitOfWork, new FakeTenant(organization.Id, Guid.NewGuid(), roles), _audit);

        var asReceptionist = await Settings(OrganizationRole.Receptionist).GetAsync(Ct);
        Assert.False(asReceptionist.CanEdit);
        Assert.Equal(WhatsAppProvider.Demo, asReceptionist.WhatsAppProvider);
        Assert.False(asReceptionist.AllowsOverlappingAppointments);
        await Assert.ThrowsAsync<ForbiddenAccessException>(() => Settings(OrganizationRole.Receptionist)
            .UpdateAsync(new UpdateOrganizationSettingsRequest { Name = "Invasão" }, Ct));

        var updated = await Settings(OrganizationRole.ClinicAdmin)
            .UpdateAsync(new UpdateOrganizationSettingsRequest { Name = "Clínica Nova", PaymentInstructions = "PIX: novo@exemplo.test" }, Ct);
        Assert.Equal(("Clínica Nova", "PIX: novo@exemplo.test", true), (updated.Name, updated.PaymentInstructions, updated.CanEdit));
        Assert.True(store.LoadedForUpdate);
        Assert.Equal(["organization.settings-updated"], _audit.Actions);
        Assert.Equal(1, _unitOfWork.Saves);
    }

    [Fact]
    public async Task Identical_reminder_is_refused_for_24_hours_without_calling_the_provider()
    {
        var source = Source();
        await UseCases(OrganizationRole.Financial).SendChargeReminderAsync(source.ChargeId, Ct);

        await AssertCodeAsync("whatsapp.reminder-duplicated",
            () => UseCasesAt(Now.AddHours(23), OrganizationRole.Financial).SendChargeReminderAsync(source.ChargeId, Ct));
        Assert.Single(_messages.Messages);
        Assert.Equal(1, _gateway.Calls);

        // Um dia depois, o mesmo lembrete pode ser gerado de novo.
        await UseCasesAt(Now.AddHours(25), OrganizationRole.Financial).SendChargeReminderAsync(source.ChargeId, Ct);
        Assert.Equal(2, _messages.Messages.Count);
    }

    [Fact]
    public async Task New_reminder_is_allowed_when_content_changed_or_the_previous_failed()
    {
        var source = Source();
        await UseCases(OrganizationRole.Financial).SendChargeReminderAsync(source.ChargeId, Ct);

        // Pagamento parcial muda o saldo: o texto muda e um novo lembrete é legítimo.
        _messages.Sources.Add(source with { Balance = 50m });
        await UseCases(OrganizationRole.Financial).SendChargeReminderAsync(source.ChargeId, Ct);
        Assert.Equal(2, _messages.Messages.Count);

        // Falha do provedor não bloqueia nova tentativa com o mesmo texto.
        var failing = Source();
        _gateway.Result = new WhatsAppSendResult(WhatsAppMessageStatus.Failed, null, "Indisponível");
        await UseCases(OrganizationRole.Financial).SendChargeReminderAsync(failing.ChargeId, Ct);
        _gateway.Result = new WhatsAppSendResult(WhatsAppMessageStatus.Simulated, null, null);
        var retry = await UseCases(OrganizationRole.Financial).SendChargeReminderAsync(failing.ChargeId, Ct);
        Assert.Equal(WhatsAppMessageStatus.Simulated, retry.Status);
    }

    [Fact]
    public async Task Unsent_reminder_can_be_discarded_and_then_generated_again()
    {
        var source = Source();
        var first = await UseCases(OrganizationRole.Financial).SendChargeReminderAsync(source.ChargeId, Ct);

        var discarded = await UseCases(OrganizationRole.Owner).DiscardAsync(first.Id, Ct);

        Assert.Equal(WhatsAppMessageStatus.Discarded, discarded.Status);
        Assert.Contains("whatsapp.reminder-discarded", _audit.Actions);
        await AssertCodeAsync("whatsapp.already-discarded", () => UseCases(OrganizationRole.Owner).DiscardAsync(first.Id, Ct));

        var again = await UseCases(OrganizationRole.Financial).SendChargeReminderAsync(source.ChargeId, Ct);
        Assert.NotEqual(first.Id, again.Id);
    }

    [Fact]
    public async Task Reminder_accepted_by_the_provider_cannot_be_discarded_and_access_is_checked()
    {
        _gateway.Result = new WhatsAppSendResult(WhatsAppMessageStatus.Submitted, "wamid.1", null);
        var sent = await UseCases(OrganizationRole.Financial).SendChargeReminderAsync(Source().ChargeId, Ct);

        await AssertCodeAsync("whatsapp.discard-submitted", () => UseCases(OrganizationRole.Financial).DiscardAsync(sent.Id, Ct));
        await Assert.ThrowsAsync<NotFoundException>(() => UseCases(OrganizationRole.Financial).DiscardAsync(Guid.NewGuid(), Ct));
        await Assert.ThrowsAsync<ForbiddenAccessException>(() => UseCases(OrganizationRole.Receptionist).DiscardAsync(sent.Id, Ct));
        Assert.Equal(WhatsAppMessageStatus.Submitted, _messages.Messages.Single().Status);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Settings_expose_the_server_scheduling_policy(bool allowOverlap)
    {
        var organization = new Organization("Clínica", OrganizationType.Clinic, Now.UtcDateTime);
        var useCases = new OrganizationSettingsUseCases(new FakeOrganizations(organization), _gateway, new FakeSchedulingPolicy(allowOverlap),
            _unitOfWork, new FakeTenant(organization.Id, Guid.NewGuid(), OrganizationRole.Psychologist), _audit);

        Assert.Equal(allowOverlap, (await useCases.GetAsync(Ct)).AllowsOverlappingAppointments);
    }

    private sealed class FakeSchedulingPolicy(bool allowOverlap) : PsicoSaaS.Application.Appointments.ISchedulingPolicy
    {
        public bool AllowOverlappingAppointments => allowOverlap;
    }

    private static async Task AssertCodeAsync(string code, Func<Task> action) =>
        Assert.Equal(code, (await Assert.ThrowsAsync<BusinessRuleException>(action)).Code);

    private sealed class FakeMessages : IWhatsAppMessageRepository, IWhatsAppQueries
    {
        public List<ChargeReminderSource> Sources { get; } = [];

        public List<WhatsAppMessage> Messages { get; } = [];

        public void Add(WhatsAppMessage message) => Messages.Add(message);

        public Task<WhatsAppMessage?> FindAsync(Guid messageId, CancellationToken cancellationToken) =>
            Task.FromResult(Messages.SingleOrDefault(m => m.Id == messageId));

        public Task<ChargeReminderSource?> GetReminderSourceAsync(Guid chargeId, CancellationToken cancellationToken) =>
            Task.FromResult(Sources.LastOrDefault(s => s.ChargeId == chargeId));

        public Task<bool> HasRecentReminderAsync(Guid chargeId, string body, DateTime sinceUtc, CancellationToken cancellationToken) =>
            Task.FromResult(Messages.Any(m => m.ChargeId == chargeId
                && m.Status is WhatsAppMessageStatus.Simulated or WhatsAppMessageStatus.Submitted
                && m.CreatedAtUtc >= sinceUtc
                && m.Body == body));

        public Task<WhatsAppMessageDto?> GetMessageAsync(Guid messageId, CancellationToken cancellationToken) =>
            Task.FromResult(Messages.Where(m => m.Id == messageId).Select(ToDto).SingleOrDefault());

        public Task<PagedResult<WhatsAppMessageDto>> ListAsync(WhatsAppMessageQuery query, CancellationToken cancellationToken) =>
            Task.FromResult(new PagedResult<WhatsAppMessageDto>(Messages.Select(ToDto).ToList(), 1, 20, Messages.Count));

        private static WhatsAppMessageDto ToDto(WhatsAppMessage m) => new(
            m.Id, m.PatientId, "Paciente", m.ChargeId, m.ToPhone, m.Provider, m.Kind, m.Status, m.Body, null,
            m.ProviderMessageId, m.Error, "Financeiro", m.CreatedAtUtc, m.SentAtUtc);
    }

    private sealed class FakeGateway(FakeUnitOfWork unitOfWork) : IWhatsAppGateway
    {
        public WhatsAppSendResult Result { get; set; } = new(WhatsAppMessageStatus.Simulated, null, null);

        public int Calls { get; private set; }

        public int SavesBeforeSend { get; private set; }

        public WhatsAppProvider Provider => WhatsAppProvider.Demo;

        public Task<WhatsAppSendResult> SendAsync(WhatsAppOutgoingMessage message, CancellationToken cancellationToken)
        {
            Calls++;
            SavesBeforeSend = unitOfWork.Saves;
            return Task.FromResult(Result);
        }
    }

    private sealed class FakeOrganizations(Organization organization) : IOrganizationSettingsStore
    {
        public bool LoadedForUpdate { get; private set; }

        public Task<Organization> GetAsync(Guid organizationId, bool forUpdate, CancellationToken cancellationToken)
        {
            LoadedForUpdate |= forUpdate;
            return Task.FromResult(organization);
        }
    }
}
