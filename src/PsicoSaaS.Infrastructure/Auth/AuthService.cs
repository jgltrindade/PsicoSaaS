using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PsicoSaaS.Application.Abstractions;
using PsicoSaaS.Application.Auditing;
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
    PasswordAttemptGuard passwordGuard,
    IClientContext client,
    ISecurityEventRecorder securityEvents,
    IOptions<JwtOptions> jwtOptions,
    TimeProvider timeProvider,
    ILogger<AuthService> logger) : IAuthService
{
    /// <summary>
    /// Mensagem única para e-mail inexistente, senha errada e bloqueio (não revela qual foi o caso).
    /// </summary>
    public const string InvalidCredentialsMessage =
        "E-mail ou senha inválidos. Após várias tentativas sem sucesso, novas tentativas ficam bloqueadas por alguns minutos; se esqueceu a senha, use \"Esqueci minha senha\".";

    /// <summary>Janela em que reapresentar um refresh token recém-rotacionado é tratado como corrida, não como roubo.</summary>
    private static readonly TimeSpan ConcurrentRefreshWindow = TimeSpan.FromSeconds(30);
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

        var result = await CompleteSignInAsync(user, organization.Id, membership.Id, Guid.CreateVersion7(), replacing: null, NewSession(), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    public async Task<AuthResult> LoginAsync(LoginRequest request, string? clientAddress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var email = request.Email.Trim();
        var user = await userManager.FindByEmailAsync(email);
        var check = await passwordGuard.CheckAsync(user, email, request.Password, clientAddress);
        if (check != PasswordCheckResult.Success)
        {
            // A trilha registra o motivo real; a resposta ao cliente continua única.
            await securityEvents.RecordAsync(new SecurityEventEntry(
                check == PasswordCheckResult.Blocked ? SecurityEventTypes.LoginBlocked : SecurityEventTypes.LoginFailed,
                UserId: user?.Id,
                Email: email,
                Details: check == PasswordCheckResult.Blocked ? "Tentativa durante bloqueio (origem ou conta)." : user is null ? "E-mail não cadastrado." : "Senha incorreta."),
                cancellationToken);
            throw new AuthenticationFailedException(InvalidCredentialsMessage);
        }

        var membership = (await LoadMembershipsAsync(user!.Id, organizationId: null, cancellationToken)).FirstOrDefault()
            ?? throw new ForbiddenAccessException("Seu usuário não possui organização ativa.");

        SetTenant(user.Id, membership);
        auditLogger.Record("auth.login", "User", user.Id.ToString());

        return await CompleteSignInAsync(user, membership.OrganizationId, membership.MembershipId, Guid.CreateVersion7(), replacing: null, NewSession(), cancellationToken);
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
            if (stored.RevocationReason == RefreshTokenRevocationReasons.Rotated && now - stored.RevokedAtUtc.Value < ConcurrentRefreshWindow)
            {
                // Outra requisição (ex.: outra aba) rotacionou este token há instantes: não é reuso malicioso.
                throw new ConcurrentRefreshException();
            }

            if (stored.RevocationReason == RefreshTokenRevocationReasons.Rotated)
            {
                // Token já rotacionado sendo reapresentado: possível roubo. Revoga a cadeia inteira.
                await RevokeFamilyAsync(stored.FamilyId, RefreshTokenRevocationReasons.ReuseDetected, now, cancellationToken);
                await db.SaveChangesAsync(cancellationToken);
                await securityEvents.RecordAsync(new SecurityEventEntry(
                    SecurityEventTypes.RefreshReuseDetected, stored.UserId, stored.OrganizationId, Details: "Sessão encerrada por reuso de refresh token."), cancellationToken);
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

        // Reivindicação atômica: só a requisição que conseguir revogar o token (ainda ativo) emite o novo.
        // Sem isso, duas renovações simultâneas criariam dois tokens válidos e driblariam a detecção de reuso.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var claimed = await db.RefreshTokens
            .Where(t => t.Id == stored.Id && t.RevokedAtUtc == null)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(t => t.RevokedAtUtc, now)
                    .SetProperty(t => t.RevocationReason, RefreshTokenRevocationReasons.Rotated),
                cancellationToken);
        if (claimed == 0)
        {
            throw new ConcurrentRefreshException();
        }

        var result = await CompleteSignInAsync(user, membership.OrganizationId, membership.MembershipId, stored.FamilyId, stored, stored.Session, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return result;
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
        await securityEvents.RecordAsync(new SecurityEventEntry(SecurityEventTypes.Logout, stored.UserId, stored.OrganizationId), cancellationToken);
    }

    public async Task<AuthResult> SwitchOrganizationAsync(Guid organizationId, string? currentRefreshToken, CancellationToken cancellationToken)
    {
        var current = tenantContext.Required;
        var now = UtcNow;

        var membership = (await LoadMembershipsAsync(current.UserId, organizationId, cancellationToken)).FirstOrDefault()
            ?? throw new NotFoundException("Organização não encontrada.");

        var user = await userManager.FindByIdAsync(current.UserId.ToString())
            ?? throw new AuthenticationFailedException(SessionExpiredMessage);

        // Trocar de organização não reinicia o limite absoluto: a nova sessão herda o da atual.
        var session = NewSession();
        if (!string.IsNullOrWhiteSpace(currentRefreshToken))
        {
            var hash = TokenService.HashRefreshToken(currentRefreshToken);
            var stored = await db.RefreshTokens
                .SingleOrDefaultAsync(t => t.TokenHash == hash && t.UserId == current.UserId, cancellationToken);
            if (stored is not null)
            {
                session = stored.Session;
                await RevokeFamilyAsync(stored.FamilyId, RefreshTokenRevocationReasons.OrganizationSwitched, now, cancellationToken);
            }
        }

        SetTenant(user.Id, membership);
        auditLogger.Record("organization.switched", nameof(Organization), organizationId.ToString());

        return await CompleteSignInAsync(user, membership.OrganizationId, membership.MembershipId, Guid.CreateVersion7(), replacing: null, session, cancellationToken);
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
        CompleteSignInAsync(user, organizationId, membershipId, Guid.CreateVersion7(), replacing: null, NewSession(), cancellationToken);

    public async Task<IReadOnlyList<SessionDto>> ListSessionsAsync(CancellationToken cancellationToken)
    {
        var userId = tenantContext.Required.UserId;
        var now = UtcNow;

        // Cada família tem no máximo um token ativo: ele representa a sessão.
        var rows = await (
                from token in db.RefreshTokens
                join organization in db.Organizations on token.OrganizationId equals organization.Id
                where token.UserId == userId && token.RevokedAtUtc == null && token.ExpiresAtUtc > now
                orderby token.CreatedAtUtc descending
                select new { Token = token, OrganizationName = organization.Name })
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        return rows.Select(r => new SessionDto(
                r.Token.FamilyId,
                ClientInfo.DescribeUserAgent(r.Token.UserAgent),
                r.Token.IpAddress,
                r.Token.OrganizationId,
                r.OrganizationName,
                r.Token.SessionStartedAtUtc,
                r.Token.CreatedAtUtc,
                r.Token.ExpiresAtUtc,
                r.Token.SessionExpiresAtUtc,
                r.Token.FamilyId == client.SessionId))
            .ToList();
    }

    public async Task<bool> RevokeSessionAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        var tenant = tenantContext.Required;
        var tokens = await db.RefreshTokens
            .Where(t => t.FamilyId == sessionId && t.UserId == tenant.UserId && t.RevokedAtUtc == null)
            .ToListAsync(cancellationToken);
        if (tokens.Count == 0)
        {
            throw new NotFoundException("Sessão não encontrada ou já encerrada.");
        }

        var now = UtcNow;
        tokens.ForEach(t => t.Revoke(now, RefreshTokenRevocationReasons.SessionRevoked));
        await db.SaveChangesAsync(cancellationToken);

        var isCurrent = sessionId == client.SessionId;
        await securityEvents.RecordAsync(new SecurityEventEntry(
            SecurityEventTypes.SessionRevoked, tenant.UserId, tenant.OrganizationId, Details: isCurrent ? "Sessão atual encerrada." : "Outra sessão encerrada pelo usuário."), cancellationToken);
        return isCurrent;
    }

    public async Task<int> RevokeOtherSessionsAsync(CancellationToken cancellationToken)
    {
        var tenant = tenantContext.Required;
        var current = client.SessionId;
        var tokens = await db.RefreshTokens
            .Where(t => t.UserId == tenant.UserId && t.RevokedAtUtc == null && t.FamilyId != current)
            .ToListAsync(cancellationToken);

        var now = UtcNow;
        tokens.ForEach(t => t.Revoke(now, RefreshTokenRevocationReasons.SessionRevoked));
        await db.SaveChangesAsync(cancellationToken);

        var sessions = tokens.Select(t => t.FamilyId).Distinct().Count();
        await securityEvents.RecordAsync(new SecurityEventEntry(
            SecurityEventTypes.OtherSessionsRevoked, tenant.UserId, tenant.OrganizationId, Details: $"{sessions} sessão(ões) encerrada(s)."), cancellationToken);
        return sessions;
    }

    public async Task<AuthResult> ChangePasswordAsync(ChangePasswordRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var tenant = tenantContext.Required;
        var user = await userManager.FindByIdAsync(tenant.UserId.ToString())
            ?? throw new AuthenticationFailedException(SessionExpiredMessage);

        // Mesmo limitador do login: a senha atual não pode ser descoberta por tentativas nesta tela.
        var check = await passwordGuard.CheckAsync(user, user.Email!, request.CurrentPassword, client.IpAddress);
        if (check != PasswordCheckResult.Success)
        {
            await securityEvents.RecordAsync(new SecurityEventEntry(
                SecurityEventTypes.PasswordChangeFailed, user.Id, tenant.OrganizationId,
                Details: check == PasswordCheckResult.Blocked ? "Tentativa durante bloqueio." : "Senha atual incorreta."), cancellationToken);
            throw check == PasswordCheckResult.Blocked
                ? new BusinessRuleException("auth.password-attempts-blocked", "Muitas tentativas sem sucesso. Tente novamente em alguns minutos.")
                : new BusinessRuleException("auth.current-password-invalid", "Senha atual incorreta.");
        }

        if (request.CurrentPassword == request.NewPassword)
        {
            throw new BusinessRuleException("auth.password-unchanged", "A nova senha deve ser diferente da atual.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var changed = await userManager.ChangePasswordAsync(user, request.CurrentPassword, request.NewPassword);
        if (!changed.Succeeded)
        {
            throw new BusinessRuleException("auth.password-invalid", string.Join(" ", changed.Errors.Select(e => e.Description).Distinct()));
        }

        // Todas as sessões (inclusive a atual) são encerradas; este aparelho recebe uma sessão nova.
        var now = UtcNow;
        var tokens = await db.RefreshTokens.Where(t => t.UserId == user.Id && t.RevokedAtUtc == null).ToListAsync(cancellationToken);
        tokens.ForEach(t => t.Revoke(now, RefreshTokenRevocationReasons.PasswordChanged));
        auditLogger.Record("auth.password-changed", "User", user.Id.ToString());

        var result = await CompleteSignInAsync(user, tenant.OrganizationId, tenant.MembershipId, Guid.CreateVersion7(), replacing: null, NewSession(), cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        await securityEvents.RecordAsync(new SecurityEventEntry(
            SecurityEventTypes.PasswordChanged, user.Id, tenant.OrganizationId,
            Details: $"{tokens.Select(t => t.FamilyId).Distinct().Count()} sessão(ões) anterior(es) encerrada(s)."), cancellationToken);
        return result;
    }

    /// <summary>Sessão nova (login): limite absoluto a partir de agora e dados mínimos do aparelho.</summary>
    private SessionInfo NewSession()
    {
        var now = UtcNow;
        return new SessionInfo(now, now.AddDays(jwtOptions.Value.SessionAbsoluteDays), client.UserAgent, ClientInfo.MaskIp(client.IpAddress));
    }

    private async Task<AuthResult> CompleteSignInAsync(
        ApplicationUser user,
        Guid organizationId,
        Guid membershipId,
        Guid familyId,
        RefreshToken? replacing,
        SessionInfo session,
        CancellationToken cancellationToken)
    {
        var now = UtcNow;
        // O access token carrega a sessão (família do refresh token): revogá-la invalida o token na hora.
        var (accessToken, accessExpiresAt) = tokenService.CreateAccessToken(user, organizationId, membershipId, familyId);

        var rawRefreshToken = TokenService.GenerateRefreshToken();
        var refreshExpiresAt = now.AddDays(jwtOptions.Value.RefreshTokenDays);
        var refreshEntity = new RefreshToken(user.Id, organizationId, familyId, TokenService.HashRefreshToken(rawRefreshToken), now, refreshExpiresAt, session);
        db.RefreshTokens.Add(refreshEntity);
        replacing?.Revoke(now, RefreshTokenRevocationReasons.Rotated, refreshEntity.Id);

        await db.SaveChangesAsync(cancellationToken);

        var sessionResponse = await BuildSessionAsync(user, organizationId, cancellationToken);
        return new AuthResult(new AuthResponse(accessToken, accessExpiresAt, sessionResponse), rawRefreshToken, refreshEntity.ExpiresAtUtc);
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
