using System.ComponentModel.DataAnnotations;

namespace PsicoSaaS.Application.Auth;

/// <summary>Sessão ativa do usuário (uma família de refresh tokens, em um navegador/aparelho).</summary>
/// <param name="Device">Resumo do navegador (ex.: "Chrome no Windows").</param>
/// <param name="IpAddress">IP mascarado (ex.: 192.168.0.x).</param>
/// <param name="LastActivityAtUtc">Última renovação do token.</param>
/// <param name="IdleExpiresAtUtc">Expira se não houver uso até esta data.</param>
/// <param name="AbsoluteExpiresAtUtc">Limite absoluto: depois disso, é preciso entrar de novo.</param>
public sealed record SessionDto(
    Guid Id,
    string Device,
    string? IpAddress,
    Guid OrganizationId,
    string OrganizationName,
    DateTime StartedAtUtc,
    DateTime LastActivityAtUtc,
    DateTime IdleExpiresAtUtc,
    DateTime AbsoluteExpiresAtUtc,
    bool IsCurrent);

public sealed class ChangePasswordRequest
{
    [Required(ErrorMessage = "Informe a senha atual.")]
    [StringLength(128, ErrorMessage = "A senha deve ter no máximo {1} caracteres.")]
    public string CurrentPassword { get; init; } = string.Empty;

    [Required(ErrorMessage = "Informe a nova senha.")]
    [StringLength(128, MinimumLength = 10, ErrorMessage = "A senha deve ter entre {2} e {1} caracteres.")]
    public string NewPassword { get; init; } = string.Empty;
}
