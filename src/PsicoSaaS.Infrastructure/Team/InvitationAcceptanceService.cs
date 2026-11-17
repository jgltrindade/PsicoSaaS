using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using PsicoSaaS.Application.Abstractions;
using PsicoSaaS.Application.Auditing;
using PsicoSaaS.Application.Auth;
using PsicoSaaS.Application.Team;
using PsicoSaaS.Domain.Entities;
using PsicoSaaS.Domain.Enums;
using PsicoSaaS.Domain.Exceptions;
using PsicoSaaS.Infrastructure.Auth;
using PsicoSaaS.Infrastructure.Identity;
using PsicoSaaS.Infrastructure.Persistence;
using PsicoSaaS.Infrastructure.Tenancy;

namespace PsicoSaaS.Infrastructure.Team;

/// <summary>
/// Visualização e aceite de convites (endpoints anônimos protegidos pelo token).
/// <list type="bullet">
/// <item>Conta existente: exige a senha atual da conta (com bloqueio por tentativas). Nunca altera a senha.</item>
/// <item>Conta nova: cria a conta com o nome e a senha escolhidos pela própria pessoa.</item>
/// </list>
/// Em ambos os casos a associação é criada só agora, com os papéis do convite, e a sessão é iniciada
/// na organização que convidou.
/// </summary>
public sealed class InvitationAcceptanceService(
    AppDbContext db,
    UserManager<ApplicationUser> userManager,
    TenantContext tenantContext,
    IAuditLogger auditLogger,
    AuthService authService,
    PasswordAttemptGuard passwordGuard,
    ISecurityEventRecorder securityEvents,
    TimeProvider timeProvider) : IInvitationAcceptanceService
{
    private const string InvalidInvitation = "Convite inválido ou expirado. Peça um novo convite a quem convidou você.";

    public async Task<InvitationPreviewDto> PreviewAsync(string token, CancellationToken cancellationToken)
    {
        var (invitation, organization) = await LoadPendingAsync(token, track: false, cancellationToken);
        var accountExists = await userManager.FindByEmailAsync(invitation.Email) is not null;

        return new InvitationPreviewDto(
            organization.Name,
            organization.Type,
            invitation.Email,
            invitation.FullName,
            invitation.Roles,
            invitation.ExpiresAtUtc,
            accountExists);
    }

    public async Task<AuthResult> AcceptAsync(AcceptInvitationRequest request, string? clientAddress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var now = timeProvider.GetUtcNow().UtcDateTime;

        // A senha de conta existente é conferida fora da transação: a tentativa falha precisa ficar
        // gravada (bloqueio por tentativas), e não ser desfeita junto com o rollback.
        var (pending, _) = await LoadPendingAsync(request.Token, track: false, cancellationToken);
        var existingUser = await userManager.FindByEmailAsync(pending.Email);
        if (existingUser is not null)
        {
            await VerifyExistingUserAsync(existingUser, request.Password, clientAddress);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var (invitation, _) = await LoadPendingAsync(request.Token, track: true, cancellationToken);
        var user = existingUser ?? await CreateUserAsync(invitation, request, now);

        // A partir daqui as gravações pertencem à organização do convite.
        tenantContext.Set(new TenantInfo(invitation.OrganizationId, user.Id, Guid.Empty, invitation.Roles.ToHashSet()));

        if (await db.OrganizationMemberships.AnyAsync(m => m.UserId == user.Id, cancellationToken))
        {
            throw new BusinessRuleException("invitation.already-member", "Você já faz parte desta organização. Entre normalmente.");
        }

        var membership = new OrganizationMembership(invitation.OrganizationId, user.Id, invitation.Roles, now);
        db.OrganizationMemberships.Add(membership);
        invitation.Accept(user.Id, now);
        tenantContext.Set(new TenantInfo(invitation.OrganizationId, user.Id, membership.Id, invitation.Roles.ToHashSet()));
        auditLogger.Record("team.invitation.accepted", nameof(OrganizationInvitation), invitation.Id.ToString(),
            new { Roles = invitation.Roles.Select(r => r.ToString()) });
        await db.SaveChangesAsync(cancellationToken);

        var result = await authService.IssueSessionAsync(user, invitation.OrganizationId, membership.Id, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    private async Task<ApplicationUser> CreateUserAsync(OrganizationInvitation invitation, AcceptInvitationRequest request, DateTime now)
    {
        var user = new ApplicationUser
        {
            Id = Guid.CreateVersion7(),
            UserName = invitation.Email,
            Email = invitation.Email,
            FullName = string.IsNullOrWhiteSpace(request.FullName) ? invitation.FullName : request.FullName.Trim(),
            CreatedAtUtc = now,
        };

        var created = await userManager.CreateAsync(user, request.Password);
        if (!created.Succeeded)
        {
            throw new BusinessRuleException("invitation.user-invalid", string.Join(" ", created.Errors.Select(e => e.Description).Distinct()));
        }

        return user;
    }

    /// <summary>
    /// Comprova a posse da conta existente com as mesmas regras do login (limite por origem e por conta).
    /// Quem tem o link já sabe que a conta existe, então aqui as mensagens podem ser específicas.
    /// </summary>
    private async Task VerifyExistingUserAsync(ApplicationUser user, string password, string? clientAddress)
    {
        var check = await passwordGuard.CheckAsync(user, user.Email!, password, clientAddress);
        if (check != PasswordCheckResult.Success)
        {
            await securityEvents.RecordAsync(new SecurityEventEntry(
                SecurityEventTypes.InvitationAcceptFailed, user.Id, Email: user.Email,
                Details: check == PasswordCheckResult.Blocked ? "Tentativa durante bloqueio." : "Senha incorreta ao aceitar convite."));
        }

        switch (check)
        {
            case PasswordCheckResult.Blocked:
                throw new BusinessRuleException("invitation.locked", "Muitas tentativas sem sucesso. Tente novamente em alguns minutos ou use \"Esqueci minha senha\".");
            case PasswordCheckResult.Invalid:
                throw new BusinessRuleException("invitation.password", "Senha incorreta. Use a senha que você já utiliza no PsicoSaaS.");
        }
    }

    /// <summary>
    /// Ainda não há organização ativa: busca pelo hash do token ignorando o filtro de tenant
    /// (a consulta é restrita ao convite do próprio token).
    /// </summary>
    private async Task<(OrganizationInvitation Invitation, Organization Organization)> LoadPendingAsync(string token, bool track, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            throw new BusinessRuleException("invitation.invalid", InvalidInvitation);
        }

        var hash = InvitationTokens.Hash(token);
        var query = db.OrganizationInvitations.IgnoreQueryFilters([AppDbContext.TenantFilter]);
        var invitation = await (track ? query : query.AsNoTracking()).SingleOrDefaultAsync(i => i.TokenHash == hash, cancellationToken);
        var organization = invitation is null
            ? null
            : await db.Organizations.AsNoTracking().SingleOrDefaultAsync(o => o.Id == invitation.OrganizationId && o.IsActive, cancellationToken);

        if (invitation is null || organization is null || invitation.StatusAt(timeProvider.GetUtcNow().UtcDateTime) != InvitationStatus.Pending)
        {
            throw new BusinessRuleException("invitation.invalid", InvalidInvitation);
        }

        return (invitation, organization);
    }
}
