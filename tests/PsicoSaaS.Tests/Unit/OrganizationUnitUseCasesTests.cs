using PsicoSaaS.Application.Abstractions;
using PsicoSaaS.Application.Organizations;
using PsicoSaaS.Domain.Entities;
using PsicoSaaS.Domain.Enums;
using PsicoSaaS.Domain.Exceptions;

namespace PsicoSaaS.Tests.Unit;

/// <summary>
/// Piloto da ADR-027: os casos de uso de unidades rodam sem banco, com portas em memória.
/// (O comportamento completo contra o MySQL continua coberto por <c>UnitsTests</c>.)
/// </summary>
public sealed class OrganizationUnitUseCasesTests
{
    private static readonly Guid OrganizationId = Guid.NewGuid();

    private readonly FakeUnits _units = new();
    private readonly FakeUnitOfWork _unitOfWork = new();
    private readonly FakeAudit _audit = new();

    private OrganizationUnitUseCases UseCases(params OrganizationRole[] roles) =>
        new(_units, _units, _unitOfWork, new FakeTenant(new TenantInfo(OrganizationId, Guid.NewGuid(), Guid.NewGuid(), roles.ToHashSet())), _audit);

    private static SaveOrganizationUnitRequest Request(string name, string? address = null, bool isActive = true) =>
        new() { Name = name, Address = address, IsActive = isActive };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Admin_creates_unit_in_active_organization_with_audit_and_single_save()
    {
        var created = await UseCases(OrganizationRole.ClinicAdmin).CreateAsync(Request("  Unidade Centro ", " Rua Fictícia, 1 "), Ct);

        Assert.Equal(("Unidade Centro", "Rua Fictícia, 1", true), (created.Name, created.Address, created.IsActive));
        var stored = Assert.Single(_units.Items);
        Assert.Equal(OrganizationId, stored.OrganizationId);
        Assert.Equal(["organization.unit-created"], _audit.Actions);
        Assert.Equal(1, _unitOfWork.Saves);
    }

    [Fact]
    public async Task Unit_can_be_created_already_inactive()
    {
        var created = await UseCases(OrganizationRole.Owner).CreateAsync(Request("Unidade Antiga", isActive: false), Ct);
        Assert.False(created.IsActive);
    }

    [Theory]
    [InlineData(OrganizationRole.Receptionist)]
    [InlineData(OrganizationRole.Psychologist)]
    [InlineData(OrganizationRole.Financial)]
    public async Task Other_roles_cannot_manage_units_and_nothing_is_saved(OrganizationRole role)
    {
        await Assert.ThrowsAsync<ForbiddenAccessException>(() => UseCases(role).CreateAsync(Request("Indevida"), Ct));
        await Assert.ThrowsAsync<ForbiddenAccessException>(() => UseCases(role).UpdateAsync(Guid.NewGuid(), Request("Indevida"), Ct));
        Assert.Empty(_units.Items);
        Assert.Equal(0, _unitOfWork.Saves);
    }

    [Fact]
    public async Task Duplicated_name_is_rejected_on_create_and_update_but_renaming_itself_is_allowed()
    {
        var useCases = UseCases(OrganizationRole.Owner);
        var centro = await useCases.CreateAsync(Request("Unidade Centro"), Ct);
        var norte = await useCases.CreateAsync(Request("Unidade Norte"), Ct);

        var duplicate = await Assert.ThrowsAsync<BusinessRuleException>(() => useCases.CreateAsync(Request("unidade centro"), Ct));
        Assert.Equal("unit.duplicated", duplicate.Code);
        await Assert.ThrowsAsync<BusinessRuleException>(() => useCases.UpdateAsync(norte.Id, Request("Unidade Centro"), Ct));

        var renamed = await useCases.UpdateAsync(centro.Id, Request("Unidade Centro", "Novo endereço"), Ct);
        Assert.Equal("Novo endereço", renamed.Address);
    }

    [Fact]
    public async Task Updating_unknown_unit_is_not_found_and_deactivation_is_audited()
    {
        var useCases = UseCases(OrganizationRole.Owner);
        await Assert.ThrowsAsync<NotFoundException>(() => useCases.UpdateAsync(Guid.NewGuid(), Request("Qualquer"), Ct));

        var unit = await useCases.CreateAsync(Request("Unidade Sul"), Ct);
        var deactivated = await useCases.UpdateAsync(unit.Id, Request("Unidade Sul", isActive: false), Ct);

        Assert.False(deactivated.IsActive);
        Assert.Equal(["organization.unit-created", "organization.unit-updated"], _audit.Actions);
    }

    [Fact]
    public async Task Listing_delegates_to_the_query_port()
    {
        var useCases = UseCases(OrganizationRole.Receptionist);
        _units.Add(new OrganizationUnit(OrganizationId, "Ativa", null));
        var inactive = new OrganizationUnit(OrganizationId, "Inativa", null);
        inactive.Update("Inativa", null, isActive: false);
        _units.Add(inactive);

        Assert.Equal(["Ativa"], (await useCases.ListAsync(includeInactive: false, Ct)).Select(u => u.Name));
        Assert.Equal(2, (await useCases.ListAsync(includeInactive: true, Ct)).Count);
    }

    private sealed class FakeUnits : IOrganizationUnitRepository, IOrganizationUnitQueries
    {
        public List<OrganizationUnit> Items { get; } = [];

        public Task<OrganizationUnit?> FindAsync(Guid id, CancellationToken cancellationToken) =>
            Task.FromResult(Items.SingleOrDefault(u => u.Id == id));

        // Mesmo comportamento do banco (collation sem diferenciar maiúsculas).
        public Task<bool> NameExistsAsync(string name, Guid? exceptUnitId, CancellationToken cancellationToken) =>
            Task.FromResult(Items.Any(u => string.Equals(u.Name, name, StringComparison.OrdinalIgnoreCase) && u.Id != exceptUnitId));

        public void Add(OrganizationUnit unit) => Items.Add(unit);

        public Task<IReadOnlyList<OrganizationUnitDto>> ListAsync(bool includeInactive, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<OrganizationUnitDto>>(Items
                .Where(u => includeInactive || u.IsActive)
                .OrderBy(u => u.Name, StringComparer.Ordinal)
                .Select(u => new OrganizationUnitDto(u.Id, u.Name, u.Address, u.IsActive))
                .ToList());
    }

    private sealed class FakeUnitOfWork : IUnitOfWork
    {
        public int Saves { get; private set; }

        public Task SaveChangesAsync(CancellationToken cancellationToken)
        {
            Saves++;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeAudit : IAuditLogger
    {
        public List<string> Actions { get; } = [];

        public void Record(string action, string entityName, string? entityId, object? metadata = null) => Actions.Add(action);
    }

    private sealed class FakeTenant(TenantInfo tenant) : ITenantContext
    {
        public TenantInfo? Current => tenant;

        public TenantInfo Required => tenant;
    }
}
