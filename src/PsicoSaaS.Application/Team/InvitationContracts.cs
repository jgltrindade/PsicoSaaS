using System.ComponentModel.DataAnnotations;
using PsicoSaaS.Application.Auth;
using PsicoSaaS.Domain.Entities;
using PsicoSaaS.Domain.Enums;

namespace PsicoSaaS.Application.Team;

/// <summary>Convite visto pelo gestor. Não indica se o e-mail já tem conta no sistema.</summary>
public sealed record InvitationDto(
    Guid Id,
    string Email,
    string FullName,
    IReadOnlyList<OrganizationRole> Roles,
    InvitationStatus Status,
    DateTime CreatedAtUtc,
    DateTime ExpiresAtUtc);

public sealed class CreateInvitationRequest
{
    [Required(ErrorMessage = "Informe o nome completo.")]
    [StringLength(OrganizationInvitation.FullNameMaxLength, MinimumLength = 3, ErrorMessage = "O nome deve ter entre {2} e {1} caracteres.")]
    public string FullName { get; init; } = string.Empty;

    [Required(ErrorMessage = "Informe o e-mail.")]
    [EmailAddress(ErrorMessage = "Informe um e-mail válido.")]
    [StringLength(OrganizationInvitation.EmailMaxLength, ErrorMessage = "O e-mail deve ter no máximo {1} caracteres.")]
    public string Email { get; init; } = string.Empty;

    [Required(ErrorMessage = "Selecione ao menos um papel.")]
    [MinLength(1, ErrorMessage = "Selecione ao menos um papel.")]
    public IReadOnlyList<OrganizationRole> Roles { get; init; } = [];
}

/// <summary>Token recebido no link do convite (enviado no corpo, nunca na URL da API).</summary>
public class InvitationTokenRequest
{
    [Required(ErrorMessage = "Convite inválido.")]
    [StringLength(200, MinimumLength = 20, ErrorMessage = "Convite inválido.")]
    public string Token { get; init; } = string.Empty;
}

/// <summary>
/// Aceite do convite. Conta existente: <see cref="Password"/> é a senha atual (prova de que a pessoa
/// é dona da conta). Conta nova: <see cref="FullName"/> e <see cref="Password"/> criam a conta.
/// </summary>
public sealed class AcceptInvitationRequest : InvitationTokenRequest
{
    [StringLength(OrganizationInvitation.FullNameMaxLength, MinimumLength = 3, ErrorMessage = "O nome deve ter entre {2} e {1} caracteres.")]
    public string? FullName { get; init; }

    [Required(ErrorMessage = "Informe a senha.")]
    [StringLength(128, ErrorMessage = "A senha deve ter no máximo {1} caracteres.")]
    public string Password { get; init; } = string.Empty;
}

/// <summary>
/// Dados exibidos a quem abriu o link. <see cref="AccountExists"/> só é revelado ao portador do
/// token (enviado ao próprio e-mail), para mostrar o formulário certo.
/// </summary>
public sealed record InvitationPreviewDto(
    string OrganizationName,
    OrganizationType OrganizationType,
    string Email,
    string FullName,
    IReadOnlyList<OrganizationRole> Roles,
    DateTime ExpiresAtUtc,
    bool AccountExists);

/// <summary>Visualização e aceite (anônimos, protegidos pelo token do convite).</summary>
public interface IInvitationAcceptanceService
{
    Task<InvitationPreviewDto> PreviewAsync(string token, CancellationToken cancellationToken);

    Task<AuthResult> AcceptAsync(AcceptInvitationRequest request, string? clientAddress, CancellationToken cancellationToken);
}
