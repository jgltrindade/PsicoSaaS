using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PsicoSaaS.Application.Abstractions;
using PsicoSaaS.Application.Auth;
using PsicoSaaS.Domain.Entities;
using PsicoSaaS.Domain.Enums;
using PsicoSaaS.Domain.Exceptions;
using PsicoSaaS.Infrastructure.Identity;
using PsicoSaaS.Infrastructure.Persistence;
using PsicoSaaS.Infrastructure.Tenancy;

namespace PsicoSaaS.Infrastructure.Auth;

public sealed partial class AuthService(
    AppDbContext db,
    UserManager<ApplicationUser> userManager,
    TenantContext tenantContext,
    IAuditLogger auditLogger,
    TokenService tokenService,
    IOptions<JwtOptions> jwtOptions,
    TimeProvider timeProvider,
    ILogger<AuthService> logger) : IAuthService
{
    private const string InvalidCredentialsMessage = "E-mail ou senha inválidos.";
    private const string SessionExpiredMessage = "Sessão expirada. Entre novamente.";

    private DateTime UtcNow => timeProvider.GetUtcNow().UtcDateTime;

    public async Task<AuthResult> RegisterOrganizationAsync(RegisterOrganizationRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var organizationType = request.OrganizationType
            ?? throw new BusinessRuleException("registration.organization-type", "Informe o tipo de organização.");

        var now = UtcNow;
        var email = request.Email.Trim();

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var user = new ApplicationUser
        {
            Id = Guid.CreateVersion7(),
            UserName = email,
            Email = email,
            FullName = request.FullName.Trim(),
            CreatedAtUtc = now,
        };

        var created = await userManager.CreateAsync(user, request.Password);
        if (!created.Succeeded)
        {
            throw new BusinessRuleException(
                "registration.invalid",
                string.Join(" ", created.Errors.Select(e => e.Description).Distinct()));
        }

        var organization = new Organization(request.OrganizationName, organizationType, now);
        db.Organizations.Add(organization);

        // Consultório individual: o criador administra e atende. Clínica: Owner, e também
        // Psychologist somente se indicado. Papel administrativo não concede acesso clínico.
        OrganizationRole[] roles = organizationType == OrganizationType.Individual || request.OwnerIsPsychologist
            ? [OrganizationRole.Owner, OrganizationRole.Psychologist]
            : [OrganizationRole.Owner];

        var membership = new OrganizationMembership(organization.Id, user.Id, roles, now);
        tenantContext.Set(new TenantInfo(organization.Id, user.Id, membership.Id, roles.ToHashSet()));
        db.OrganizationMemberships.Add(membership);

        auditLogger.Record("organization.registered", nameof(Organization), organization.Id.ToString(), new { Type = organizationType.ToString() });

        var result = await CompleteSignInAsync(user, organization.Id, membership.Id, Guid.CreateVersion7(), replacing: null, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    public async Task<AuthResult> LoginAsync(LoginRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var user = await userManager.FindByEmailAsync(request.Email.Trim());
        if (user is null)
        {
            throw new AuthenticationFailedException(InvalidCredentialsMessage);
        }

        if (await userManager.IsLockedOutAsync(user))
        {
            throw new AuthenticationFailedException("Conta temporariamente bloqueada por excesso de tentativas. Tente novamente mais tarde.");
        }

        if (!await userManager.CheckPasswordAsync(user, request.Password))
        {
            await userManager.AccessFailedAsync(user);
            throw new AuthenticationFailedException(InvalidCredentialsMessage);
        }

        await userManager.ResetAccessFailedCountAsync(user);

        var membership = (await LoadMembershipsAsync(user.Id, organizationId: null, cancellationToken)).FirstOrDefault()
            ?? throw new ForbiddenAccessException("Seu usuário não possui organização ativa.");

        SetTenant(user.Id, membership);
        auditLogger.Record("auth.login", "User", user.Id.ToString());

        return await CompleteSignInAsync(user, membership.OrganizationId, membership.MembershipId, Guid.CreateVersion7(), replacing: null, cancellationToken);
    }

    public async Task<AuthResult> RefreshAsync(string refreshToken, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(refreshToken))
        {
            throw new AuthenticationFailedException(SessionExpiredMessage);
        }

        var now = UtcNow;
        var hash = TokenService.HashRefreshToken(refreshToken);
        var stored = await db.RefreshTokens.SingleOrDefaultAsync(t => t.TokenHash == hash, cancellationToken)
            ?? throw new AuthenticationFailedException(SessionExpiredMessage);

        if (stored.RevokedAtUtc is not null)
        {
            if (stored.RevocationReason == RefreshTokenRevocationReasons.Rotated)
            {
                // Token já rotacionado sendo reapresentado: possível roubo. Revoga a cadeia inteira.
                await RevokeFamilyAsync(stored.FamilyId, RefreshTokenRevocationReasons.ReuseDetected, now, cancellationToken);
                await db.SaveChangesAsync(cancellationToken);
                LogRefreshTokenReuse(logger, stored.UserId, stored.FamilyId);
            }

            throw new AuthenticationFailedException(SessionExpiredMessage);
        }

        if (!stored.IsActive(now))
        {
            throw new AuthenticationFailedException(SessionExpiredMessage);
        }

        var membership = (await LoadMembershipsAsync(stored.UserId, stored.OrganizationId, cancellationToken)).FirstOrDefault();
        var user = await userManager.FindByIdAsync(stored.UserId.ToString());

        if (membership is null || user is null || await userManager.IsLockedOutAsync(user))
        {
            stored.Revoke(now, RefreshTokenRevocationReasons.MembershipInvalid);
            await db.SaveChangesAsync(cancellationToken);
            throw new AuthenticationFailedException(SessionExpiredMessage);
        }

        SetTenant(user.Id, membership);
        return await CompleteSignInAsync(user, membership.OrganizationId, membership.MembershipId, stored.FamilyId, stored, cancellationToken);
    }

    public async Task LogoutAsync(string? refreshToken, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(refreshToken))
        {
            return;
        }

        var hash = TokenService.HashRefreshToken(refreshToken);
        var stored = await db.RefreshTokens.SingleOrDefaultAsync(t => t.TokenHash == hash, cancellationToken);
        if (stored is null)
        {
            return;
        }

        await RevokeFamilyAsync(stored.FamilyId, RefreshTokenRevocationReasons.Logout, UtcNow, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<AuthResult> SwitchOrganizationAsync(Guid organizationId, string? currentRefreshToken, CancellationToken cancellationToken)
    {
        var current = tenantContext.Required;
        var now = UtcNow;

        var membership = (await LoadMembershipsAsync(current.UserId, organizationId, cancellationToken)).FirstOrDefault()
            ?? throw new NotFoundException("Organização não encontrada.");

        var user = await userManager.FindByIdAsync(current.UserId.ToString())
            ?? throw new AuthenticationFailedException(SessionExpiredMessage);

        if (!string.IsNullOrWhiteSpace(currentRefreshToken))
        {
            var hash = TokenService.HashRefreshToken(currentRefreshToken);
            var stored = await db.RefreshTokens
                .SingleOrDefaultAsync(t => t.TokenHash == hash && t.UserId == current.UserId, cancellationToken);
            if (stored is not null)
            {
                await RevokeFamilyAsync(stored.FamilyId, RefreshTokenRevocationReasons.OrganizationSwitched, now, cancellationToken);
            }
        }

        SetTenant(user.Id, membership);
        auditLogger.Record("organization.switched", nameof(Organization), organizationId.ToString());

        return await CompleteSignInAsync(user, membership.OrganizationId, membership.MembershipId, Guid.CreateVersion7(), replacing: null, cancellationToken);
    }

    public async Task<SessionResponse> GetSessionAsync(CancellationToken cancellationToken)
    {
        var current = tenantContext.Required;
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == current.UserId, cancellationToken)
            ?? throw new NotFoundException("Usuário não encontrado.");

        return await BuildSessionAsync(user, current.OrganizationId, cancellationToken);
    }

    public async Task<IReadOnlyList<OrganizationSummaryDto>> GetOrganizationsAsync(CancellationToken cancellationToken)
    {
        var current = tenantContext.Required;
        var memberships = await LoadMembershipsAsync(current.UserId, organizationId: null, cancellationToken);
        return memberships.Select(m => m.ToSummary()).ToList();
    }

    /// <summary>
    /// Inicia uma sessão nova (nova família de refresh token) para uma associação já validada pelo
    /// chamador — usado no aceite de convite, após comprovar a senha ou criar a conta.
    /// </summary>
    public Task<AuthResult> IssueSessionAsync(ApplicationUser user, Guid organizationId, Guid membershipId, CancellationToken cancellationToken) =>
        CompleteSignInAsync(user, organizationId, membershipId, Guid.CreateVersion7(), replacing: null, cancellationToken);

    private async Task<AuthResult> CompleteSignInAsync(
        ApplicationUser user,
        Guid organizationId,
        Guid membershipId,
        Guid familyId,
        RefreshToken? replacing,
        CancellationToken cancellationToken)
    {
        var now = UtcNow;
        var (accessToken, accessExpiresAt) = tokenService.CreateAccessToken(user, organizationId, membershipId);

        var rawRefreshToken = TokenService.GenerateRefreshToken();
        var refreshExpiresAt = now.AddDays(jwtOptions.Value.RefreshTokenDays);
        var refreshEntity = new RefreshToken(user.Id, organizationId, familyId, TokenService.HashRefreshToken(rawRefreshToken), now, refreshExpiresAt);
        db.RefreshTokens.Add(refreshEntity);
        replacing?.Revoke(now, RefreshTokenRevocationReasons.Rotated, refreshEntity.Id);

        await db.SaveChangesAsync(cancellationToken);

        var session = await BuildSessionAsync(user, organizationId, cancellationToken);
        return new AuthResult(new AuthResponse(accessToken, accessExpiresAt, session), rawRefreshToken, refreshExpiresAt);
    }

    private async Task<SessionResponse> BuildSessionAsync(ApplicationUser user, Guid activeOrganizationId, CancellationToken cancellationToken)
    {
        var organizations = (await LoadMembershipsAsync(user.Id, organizationId: null, cancellationToken))
            .Select(m => m.ToSummary())
            .ToList();

        var active = organizations.FirstOrDefault(o => o.Id == activeOrganizationId)
            ?? throw new NotFoundException("Organização não encontrada.");

        return new SessionResponse(new SessionUserDto(user.Id, user.FullName, user.Email ?? string.Empty), active, organizations);
    }

    /// <summary>
    /// Associações ativas do usuário em organizações ativas. Ignora o filtro de tenant porque é
    /// usada antes/na troca da organização ativa; a consulta é sempre restrita ao usuário informado.
    /// </summary>
    private async Task<List<MembershipProjection>> LoadMembershipsAsync(Guid userId, Guid? organizationId, CancellationToken cancellationToken)
    {
        var rows = await db.OrganizationMemberships
            .IgnoreQueryFilters([AppDbContext.TenantFilter])
            .AsNoTracking()
            .Where(m => m.UserId == userId && m.IsActive && m.Organization!.IsActive)
            .Where(m => organizationId == null || m.OrganizationId == organizationId)
            .OrderBy(m => m.CreatedAtUtc)
            .Select(m => new
            {
                MembershipId = m.Id,
                m.OrganizationId,
                OrganizationName = m.Organization!.Name,
                OrganizationType = m.Organization.Type,
                Roles = m.Roles.Select(r => r.Role).ToList(),
            })
            .ToListAsync(cancellationToken);

        return rows
            .Where(r => r.Roles.Count > 0)
            .Select(r => new MembershipProjection(
                r.MembershipId,
                r.OrganizationId,
                r.OrganizationName,
                r.OrganizationType,
                r.Roles.Order().ToList()))
            .ToList();
    }

    private async Task RevokeFamilyAsync(Guid familyId, string reason, DateTime now, CancellationToken cancellationToken)
    {
        var activeTokens = await db.RefreshTokens
            .Where(t => t.FamilyId == familyId && t.RevokedAtUtc == null)
            .ToListAsync(cancellationToken);

        foreach (var token in activeTokens)
        {
            token.Revoke(now, reason);
        }
    }

    private void SetTenant(Guid userId, MembershipProjection membership) =>
        tenantContext.Set(new TenantInfo(membership.OrganizationId, userId, membership.MembershipId, membership.Roles.ToHashSet()));

    [LoggerMessage(EventId = 2001, Level = LogLevel.Warning,
        Message = "Reuso de refresh token detectado; cadeia revogada. Usuário {UserId}, família {FamilyId}.")]
    private static partial void LogRefreshTokenReuse(ILogger logger, Guid userId, Guid familyId);

    private sealed record MembershipProjection(
        Guid MembershipId,
        Guid OrganizationId,
        string OrganizationName,
        OrganizationType OrganizationType,
        List<OrganizationRole> Roles)
    {
        public OrganizationSummaryDto ToSummary() => new(OrganizationId, OrganizationName, OrganizationType, Roles);
    }
}
