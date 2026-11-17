namespace PsicoSaaS.Infrastructure.Identity;

/// <summary>
/// Refresh token persistido apenas como hash SHA-256. Tokens da mesma cadeia de rotação
/// compartilham <see cref="FamilyId"/>; o reuso de um token já rotacionado revoga a família.
/// Não é tenant-owned: é consultado antes de existir organização ativa na requisição, sempre
/// filtrado pelo hash e, depois, validado contra a associação do usuário.
/// </summary>
public class RefreshToken
{
    public const int TokenHashLength = 64;
    public const int RevocationReasonMaxLength = 50;
    public const int UserAgentMaxLength = 256;
    public const int IpAddressMaxLength = 45;

    private RefreshToken()
    {
        TokenHash = string.Empty;
    }

    public RefreshToken(Guid userId, Guid organizationId, Guid familyId, string tokenHash, DateTime createdAtUtc, DateTime expiresAtUtc, SessionInfo session)
    {
        ArgumentNullException.ThrowIfNull(session);
        Id = Guid.CreateVersion7();
        UserId = userId;
        OrganizationId = organizationId;
        FamilyId = familyId;
        TokenHash = tokenHash;
        CreatedAtUtc = createdAtUtc;
        // A inatividade renova a cada rotação, mas nunca ultrapassa o limite absoluto da sessão.
        ExpiresAtUtc = expiresAtUtc < session.ExpiresAtUtc ? expiresAtUtc : session.ExpiresAtUtc;
        SessionStartedAtUtc = session.StartedAtUtc;
        SessionExpiresAtUtc = session.ExpiresAtUtc;
        UserAgent = Truncate(session.UserAgent, UserAgentMaxLength);
        IpAddress = Truncate(session.IpAddress, IpAddressMaxLength);
    }

    public Guid Id { get; private set; }

    public Guid UserId { get; private set; }

    public Guid OrganizationId { get; private set; }

    public Guid FamilyId { get; private set; }

    public string TokenHash { get; private set; }

    public DateTime CreatedAtUtc { get; private set; }

    /// <summary>Validade por inatividade deste token (renovada a cada rotação, limitada pela sessão).</summary>
    public DateTime ExpiresAtUtc { get; private set; }

    /// <summary>Início da sessão (login): copiado em cada rotação da família.</summary>
    public DateTime SessionStartedAtUtc { get; private set; }

    /// <summary>Expiração absoluta da sessão: após ela, é preciso entrar de novo, mesmo com uso contínuo.</summary>
    public DateTime SessionExpiresAtUtc { get; private set; }

    public string? UserAgent { get; private set; }

    /// <summary>IP já mascarado (ex.: 192.168.0.x).</summary>
    public string? IpAddress { get; private set; }

    /// <summary>Dados da sessão para emitir o próximo token da mesma família.</summary>
    public SessionInfo Session => new(SessionStartedAtUtc, SessionExpiresAtUtc, UserAgent, IpAddress);

    public DateTime? RevokedAtUtc { get; private set; }

    public string? RevocationReason { get; private set; }

    public Guid? ReplacedByTokenId { get; private set; }

    public bool IsActive(DateTime nowUtc) => RevokedAtUtc is null && ExpiresAtUtc > nowUtc;

    public void Revoke(DateTime nowUtc, string reason, Guid? replacedByTokenId = null)
    {
        if (RevokedAtUtc is not null)
        {
            return;
        }

        RevokedAtUtc = nowUtc;
        RevocationReason = reason;
        ReplacedByTokenId = replacedByTokenId;
    }

    private static string? Truncate(string? value, int max) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Length <= max ? value : value[..max];
}

public static class RefreshTokenRevocationReasons
{
    public const string Rotated = "rotated";
    public const string Logout = "logout";
    public const string ReuseDetected = "reuse-detected";
    public const string OrganizationSwitched = "organization-switched";
    public const string MembershipInvalid = "membership-invalid";
    public const string SessionRevoked = "session-revoked";
    public const string PasswordChanged = "password-changed";
}

/// <summary>Dados de uma sessão (família de refresh tokens), preservados na rotação.</summary>
public sealed record SessionInfo(DateTime StartedAtUtc, DateTime ExpiresAtUtc, string? UserAgent, string? IpAddress);
