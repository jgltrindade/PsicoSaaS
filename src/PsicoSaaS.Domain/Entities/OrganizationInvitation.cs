using PsicoSaaS.Domain.Common;
using PsicoSaaS.Domain.Enums;
using PsicoSaaS.Domain.Exceptions;

namespace PsicoSaaS.Domain.Entities;

public enum InvitationStatus
{
    Pending = 1,
    Accepted = 2,
    Revoked = 3,
    Expired = 4,
}

/// <summary>
/// Convite para entrar em uma organização. Só a pessoa dona do e-mail (quem recebe o link com o
/// token) pode aceitá-lo: criando a conta ou comprovando a senha da conta existente. O gestor nunca
/// descobre se o e-mail já tinha conta — a resposta é a mesma nos dois casos.
/// O token é guardado apenas como hash SHA-256.
/// </summary>
public class OrganizationInvitation : ITenantOwned
{
    public const int EmailMaxLength = 256;
    public const int FullNameMaxLength = 200;
    public const int TokenHashLength = 64;

    private OrganizationInvitation()
    {
        Email = string.Empty;
        FullName = string.Empty;
        TokenHash = string.Empty;
        Roles = [];
    }

    public OrganizationInvitation(
        Guid organizationId,
        string email,
        string fullName,
        IEnumerable<OrganizationRole> roles,
        string tokenHash,
        Guid createdByUserId,
        DateTime createdAtUtc,
        DateTime expiresAtUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(email);
        ArgumentException.ThrowIfNullOrWhiteSpace(fullName);
        ArgumentException.ThrowIfNullOrWhiteSpace(tokenHash);

        var distinctRoles = roles.Distinct().Order().ToList();
        if (distinctRoles.Count == 0)
        {
            throw new ArgumentException("O convite precisa de ao menos um papel.", nameof(roles));
        }

        if (expiresAtUtc <= createdAtUtc)
        {
            throw new ArgumentException("A validade deve ser posterior à criação.", nameof(expiresAtUtc));
        }

        Id = Guid.CreateVersion7();
        OrganizationId = organizationId;
        Email = email.Trim();
        FullName = fullName.Trim();
        Roles = distinctRoles;
        TokenHash = tokenHash;
        CreatedByUserId = createdByUserId;
        CreatedAtUtc = createdAtUtc;
        ExpiresAtUtc = expiresAtUtc;
    }

    public Guid Id { get; private set; }

    public Guid OrganizationId { get; private set; }

    public string Email { get; private set; }

    /// <summary>Nome informado pelo gestor (saudação e sugestão para a conta nova).</summary>
    public string FullName { get; private set; }

    public IReadOnlyList<OrganizationRole> Roles { get; private set; }

    public string TokenHash { get; private set; }

    public Guid CreatedByUserId { get; private set; }

    public DateTime CreatedAtUtc { get; private set; }

    public DateTime ExpiresAtUtc { get; private set; }

    public DateTime? AcceptedAtUtc { get; private set; }

    public Guid? AcceptedUserId { get; private set; }

    public DateTime? RevokedAtUtc { get; private set; }

    public InvitationStatus StatusAt(DateTime nowUtc) =>
        AcceptedAtUtc is not null ? InvitationStatus.Accepted
        : RevokedAtUtc is not null ? InvitationStatus.Revoked
        : nowUtc >= ExpiresAtUtc ? InvitationStatus.Expired
        : InvitationStatus.Pending;

    public void Accept(Guid userId, DateTime nowUtc)
    {
        EnsurePending(nowUtc);
        AcceptedUserId = userId;
        AcceptedAtUtc = nowUtc;
    }

    public void Revoke(DateTime nowUtc)
    {
        if (StatusAt(nowUtc) is InvitationStatus.Accepted or InvitationStatus.Revoked)
        {
            throw new BusinessRuleException("invitation.closed", "Este convite já foi aceito ou cancelado.");
        }

        RevokedAtUtc = nowUtc;
    }

    private void EnsurePending(DateTime nowUtc)
    {
        if (StatusAt(nowUtc) != InvitationStatus.Pending)
        {
            throw new BusinessRuleException("invitation.invalid", "Convite inválido ou expirado. Peça um novo convite.");
        }
    }
}
