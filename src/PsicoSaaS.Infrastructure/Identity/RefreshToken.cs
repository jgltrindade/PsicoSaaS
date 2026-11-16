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

    private RefreshToken()
    {
        TokenHash = string.Empty;
    }

    public RefreshToken(Guid userId, Guid organizationId, Guid familyId, string tokenHash, DateTime createdAtUtc, DateTime expiresAtUtc)
    {
        Id = Guid.CreateVersion7();
        UserId = userId;
        OrganizationId = organizationId;
        FamilyId = familyId;
        TokenHash = tokenHash;
        CreatedAtUtc = createdAtUtc;
        ExpiresAtUtc = expiresAtUtc;
    }

    public Guid Id { get; private set; }

    public Guid UserId { get; private set; }

    public Guid OrganizationId { get; private set; }

    public Guid FamilyId { get; private set; }

    public string TokenHash { get; private set; }

    public DateTime CreatedAtUtc { get; private set; }

    public DateTime ExpiresAtUtc { get; private set; }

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
}

public static class RefreshTokenRevocationReasons
{
    public const string Rotated = "rotated";
    public const string Logout = "logout";
    public const string ReuseDetected = "reuse-detected";
    public const string OrganizationSwitched = "organization-switched";
    public const string MembershipInvalid = "membership-invalid";
}
