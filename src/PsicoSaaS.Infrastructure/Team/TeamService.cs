using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PsicoSaaS.Application.Abstractions;
using PsicoSaaS.Application.Authorization;
using PsicoSaaS.Application.Patients;
using PsicoSaaS.Application.Team;
using PsicoSaaS.Domain.Entities;
using PsicoSaaS.Domain.Enums;
using PsicoSaaS.Domain.Exceptions;
using PsicoSaaS.Infrastructure.Email;
using PsicoSaaS.Infrastructure.Identity;
using PsicoSaaS.Infrastructure.Persistence;

namespace PsicoSaaS.Infrastructure.Team;

/// <summary>
/// Gestão de membros e convites da organização ativa. Regras: somente Owner concede/retira Owner;
/// a organização mantém ao menos um Owner ativo; ninguém desativa a própria associação.
/// </summary>
public sealed class TeamService(
    AppDbContext db,
    UserManager<ApplicationUser> userManager,
    ITenantContext tenantContext,
    IAuditLogger auditLogger,
    IEmailDelivery emailDelivery,
    IOptions<EmailOptions> emailOptions,
    IOptions<InvitationOptions> invitationOptions,
    TimeProvider timeProvider) : ITeamService
{
    private const string MemberNotFound = "Membro não encontrado.";

    public async Task<IReadOnlyList<TeamMemberDto>> ListMembersAsync(CancellationToken cancellationToken)
    {
        EnsureCanManageTeam();
        var rows = await QueryMembers().ToListAsync(cancellationToken);
        return rows.Select(ToDto).OrderBy(m => m.FullName, StringComparer.CurrentCulture).ToList();
    }

    public async Task<IReadOnlyList<ProfessionalDto>> ListProfessionalsAsync(CancellationToken cancellationToken) =>
        await (
                from membership in db.OrganizationMemberships
                join user in db.Users on membership.UserId equals user.Id
                where membership.IsActive && membership.Roles.Any(r => r.Role == OrganizationRole.Psychologist)
                orderby user.FullName
                select new ProfessionalDto(user.Id, user.FullName))
            .ToListAsync(cancellationToken);

    public async Task<InvitationDto> InviteAsync(CreateInvitationRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var tenant = EnsureCanManageTeam();
        var roles = EnsureCanGrant(request.Roles);
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var email = request.Email.Trim();

        // Só revela o que o gestor já vê na própria lista de membros: se a pessoa já é desta organização.
        var existingUser = await userManager.FindByEmailAsync(email);
        if (existingUser is not null && await db.OrganizationMemberships.AnyAsync(m => m.UserId == existingUser.Id, cancellationToken))
        {
            throw new BusinessRuleException("team.already-member", "Esta pessoa já faz parte da organização.");
        }

        // Reenviar = novo convite; o anterior para o mesmo e-mail deixa de valer.
        var previous = await db.OrganizationInvitations
            .Where(i => i.Email == email && i.AcceptedAtUtc == null && i.RevokedAtUtc == null)
            .ToListAsync(cancellationToken);
        previous.ForEach(i => i.Revoke(now));

        var token = InvitationTokens.Generate();
        var invitation = new OrganizationInvitation(
            tenant.OrganizationId,
            email,
            request.FullName,
            roles,
            InvitationTokens.Hash(token),
            tenant.UserId,
            now,
            now.AddDays(invitationOptions.Value.LifespanDays));

        db.OrganizationInvitations.Add(invitation);
        auditLogger.Record("team.invitation.created", nameof(OrganizationInvitation), invitation.Id.ToString(), new { Roles = roles.Select(r => r.ToString()) });
        await db.SaveChangesAsync(cancellationToken);

        var inviterName = await db.Users.Where(u => u.Id == tenant.UserId).Select(u => u.FullName).SingleAsync(cancellationToken);
        var organizationName = await db.Organizations.Where(o => o.Id == tenant.OrganizationId).Select(o => o.Name).SingleAsync(cancellationToken);
        var link = emailOptions.Value.FrontendLink("convite", $"token={token}");
        await emailDelivery.SendAsync(
            new EmailMessage(invitation.Email, $"Convite para {organizationName} - PsicoSaaS",
                InvitationEmail.Body(invitation.FullName, inviterName, organizationName, invitation.Roles, link, invitation.ExpiresAtUtc)),
            cancellationToken);

        return ToDto(invitation, now);
    }

    public async Task<IReadOnlyList<InvitationDto>> ListInvitationsAsync(CancellationToken cancellationToken)
    {
        EnsureCanManageTeam();
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var invitations = await db.OrganizationInvitations
            .AsNoTracking()
            .Where(i => i.AcceptedAtUtc == null && i.RevokedAtUtc == null)
            .OrderByDescending(i => i.CreatedAtUtc)
            .ToListAsync(cancellationToken);
        return invitations.Select(i => ToDto(i, now)).ToList();
    }

    public async Task<InvitationDto> RevokeInvitationAsync(Guid invitationId, CancellationToken cancellationToken)
    {
        EnsureCanManageTeam();
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var invitation = await db.OrganizationInvitations.SingleOrDefaultAsync(i => i.Id == invitationId, cancellationToken)
            ?? throw new NotFoundException("Convite não encontrado.");

        invitation.Revoke(now);
        auditLogger.Record("team.invitation.revoked", nameof(OrganizationInvitation), invitation.Id.ToString());
        await db.SaveChangesAsync(cancellationToken);
        return ToDto(invitation, now);
    }

    private static InvitationDto ToDto(OrganizationInvitation invitation, DateTime now) => new(
        invitation.Id,
        invitation.Email,
        invitation.FullName,
        invitation.Roles,
        invitation.StatusAt(now),
        invitation.CreatedAtUtc,
        invitation.ExpiresAtUtc);

    public async Task<TeamMemberDto> UpdateRolesAsync(Guid membershipId, IReadOnlyList<OrganizationRole> roles, CancellationToken cancellationToken)
    {
        EnsureCanManageTeam();
        var newRoles = EnsureCanGrant(roles);
        var membership = await LoadMembershipAsync(membershipId, cancellationToken);

        var removesOwner = membership.HasRole(OrganizationRole.Owner) && !newRoles.Contains(OrganizationRole.Owner);
        if (removesOwner)
        {
            EnsureCanGrant([OrganizationRole.Owner]);
            await EnsureAnotherActiveOwnerAsync(membership.Id, cancellationToken);
        }

        membership.SetRoles(newRoles);
        auditLogger.Record("team.member.roles-changed", nameof(OrganizationMembership), membership.Id.ToString(), new { Roles = newRoles.Select(r => r.ToString()) });
        await db.SaveChangesAsync(cancellationToken);

        return await GetMemberAsync(membership.Id, cancellationToken);
    }

    public async Task<TeamMemberDto> SetActiveAsync(Guid membershipId, bool isActive, CancellationToken cancellationToken)
    {
        var tenant = EnsureCanManageTeam();
        var membership = await LoadMembershipAsync(membershipId, cancellationToken);

        if (!isActive)
        {
            if (membership.UserId == tenant.UserId)
            {
                throw new BusinessRuleException("team.self-deactivation", "Você não pode desativar o próprio acesso.");
            }

            if (membership.HasRole(OrganizationRole.Owner))
            {
                EnsureCanGrant([OrganizationRole.Owner]);
                await EnsureAnotherActiveOwnerAsync(membership.Id, cancellationToken);
            }

            membership.Deactivate();
        }
        else
        {
            membership.Activate();
        }

        auditLogger.Record(isActive ? "team.member.activated" : "team.member.deactivated", nameof(OrganizationMembership), membership.Id.ToString());
        await db.SaveChangesAsync(cancellationToken);

        return await GetMemberAsync(membership.Id, cancellationToken);
    }

    private TenantInfo EnsureCanManageTeam()
    {
        var tenant = tenantContext.Required;
        return AccessRules.CanManageTeam(tenant)
            ? tenant
            : throw new ForbiddenAccessException("Seu papel não permite gerenciar a equipe.");
    }

    private OrganizationRole[] EnsureCanGrant(IEnumerable<OrganizationRole> roles)
    {
        var tenant = tenantContext.Required;
        var distinct = roles.Distinct().ToArray();
        if (distinct.Length == 0)
        {
            throw new BusinessRuleException("team.roles-required", "Selecione ao menos um papel.");
        }

        if (distinct.Any(role => !Enum.IsDefined(role)))
        {
            throw new BusinessRuleException("team.role-invalid", "Papel inválido.");
        }

        if (distinct.Any(role => !AccessRules.CanGrantRole(tenant, role)))
        {
            throw new ForbiddenAccessException("Somente proprietários podem conceder ou retirar o papel de proprietário.");
        }

        return distinct;
    }

    private async Task EnsureAnotherActiveOwnerAsync(Guid membershipId, CancellationToken cancellationToken)
    {
        var hasAnotherOwner = await db.OrganizationMemberships.AnyAsync(
            m => m.Id != membershipId && m.IsActive && m.Roles.Any(r => r.Role == OrganizationRole.Owner),
            cancellationToken);

        if (!hasAnotherOwner)
        {
            throw new BusinessRuleException("team.last-owner", "A organização precisa de ao menos um proprietário ativo.");
        }
    }

    private async Task<OrganizationMembership> LoadMembershipAsync(Guid membershipId, CancellationToken cancellationToken) =>
        await db.OrganizationMemberships
            .Include(m => m.Roles)
            .SingleOrDefaultAsync(m => m.Id == membershipId, cancellationToken)
        ?? throw new NotFoundException(MemberNotFound);

    private async Task<TeamMemberDto> GetMemberAsync(Guid membershipId, CancellationToken cancellationToken)
    {
        var row = await QueryMembers().SingleOrDefaultAsync(m => m.MembershipId == membershipId, cancellationToken)
            ?? throw new NotFoundException(MemberNotFound);
        return ToDto(row);
    }

    private IQueryable<MemberRow> QueryMembers() =>
        from membership in db.OrganizationMemberships
        join user in db.Users on membership.UserId equals user.Id
        select new MemberRow
        {
            MembershipId = membership.Id,
            UserId = user.Id,
            FullName = user.FullName,
            Email = user.Email ?? string.Empty,
            IsActive = membership.IsActive,
            Roles = membership.Roles.Select(r => r.Role).ToList(),
        };

    private TeamMemberDto ToDto(MemberRow row) => new(
        row.MembershipId,
        row.UserId,
        row.FullName,
        row.Email,
        row.Roles.Order().ToList(),
        row.IsActive,
        row.UserId == tenantContext.Required.UserId);

    private sealed class MemberRow
    {
        public Guid MembershipId { get; init; }

        public Guid UserId { get; init; }

        public string FullName { get; init; } = string.Empty;

        public string Email { get; init; } = string.Empty;

        public bool IsActive { get; init; }

        public List<OrganizationRole> Roles { get; init; } = [];
    }
}
