using System.ComponentModel.DataAnnotations;
using PsicoSaaS.Domain.Enums;

namespace PsicoSaaS.Application.Auth;

public sealed class RegisterOrganizationRequest
{
    [Required(ErrorMessage = "Informe o nome da organização.")]
    [StringLength(200, MinimumLength = 2, ErrorMessage = "O nome da organização deve ter entre {2} e {1} caracteres.")]
    public string OrganizationName { get; init; } = string.Empty;

    [Required(ErrorMessage = "Informe o tipo de organização.")]
    public OrganizationType? OrganizationType { get; init; }

    [Required(ErrorMessage = "Informe seu nome completo.")]
    [StringLength(200, MinimumLength = 3, ErrorMessage = "O nome deve ter entre {2} e {1} caracteres.")]
    public string FullName { get; init; } = string.Empty;

    [Required(ErrorMessage = "Informe o e-mail.")]
    [EmailAddress(ErrorMessage = "Informe um e-mail válido.")]
    [StringLength(256, ErrorMessage = "O e-mail deve ter no máximo {1} caracteres.")]
    public string Email { get; init; } = string.Empty;

    [Required(ErrorMessage = "Informe a senha.")]
    [StringLength(128, MinimumLength = 10, ErrorMessage = "A senha deve ter entre {2} e {1} caracteres.")]
    public string Password { get; init; } = string.Empty;

    /// <summary>
    /// Em clínicas, indica se o criador também atende como psicólogo. Em organizações
    /// individuais o criador é sempre Owner + Psychologist.
    /// </summary>
    public bool OwnerIsPsychologist { get; init; } = true;
}

public sealed class LoginRequest
{
    [Required(ErrorMessage = "Informe o e-mail.")]
    [EmailAddress(ErrorMessage = "Informe um e-mail válido.")]
    public string Email { get; init; } = string.Empty;

    [Required(ErrorMessage = "Informe a senha.")]
    public string Password { get; init; } = string.Empty;
}

public sealed class SwitchOrganizationRequest
{
    [Required(ErrorMessage = "Informe a organização.")]
    public Guid? OrganizationId { get; init; }
}

public sealed record SessionUserDto(Guid Id, string FullName, string Email);

public sealed record OrganizationSummaryDto(
    Guid Id,
    string Name,
    OrganizationType Type,
    IReadOnlyList<OrganizationRole> Roles);

public sealed record SessionResponse(
    SessionUserDto User,
    OrganizationSummaryDto ActiveOrganization,
    IReadOnlyList<OrganizationSummaryDto> Organizations);

public sealed record AuthResponse(
    string AccessToken,
    DateTime AccessTokenExpiresAtUtc,
    SessionResponse Session);

/// <summary>Resultado interno: inclui o refresh token bruto, que só sai da API em cookie HttpOnly.</summary>
public sealed record AuthResult(
    AuthResponse Response,
    string RefreshToken,
    DateTime RefreshTokenExpiresAtUtc);

/// <summary>Credenciais ou refresh token inválidos (resposta 401 genérica).</summary>
public sealed class AuthenticationFailedException : Exception
{
    public AuthenticationFailedException()
        : base("Não foi possível autenticar.")
    {
    }

    public AuthenticationFailedException(string message)
        : base(message)
    {
    }

    public AuthenticationFailedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// Outra renovação do mesmo refresh token acabou de vencer a disputa (ex.: duas abas ao mesmo tempo).
/// Resposta 409 sem revogar a sessão: o navegador já recebeu o cookie novo e pode tentar de novo.
/// </summary>
public sealed class ConcurrentRefreshException : Exception
{
    public ConcurrentRefreshException()
        : base("A sessão acabou de ser renovada por outra requisição. Tente novamente.")
    {
    }

    public ConcurrentRefreshException(string message)
        : base(message)
    {
    }

    public ConcurrentRefreshException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
