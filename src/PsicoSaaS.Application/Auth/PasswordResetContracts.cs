using System.ComponentModel.DataAnnotations;

namespace PsicoSaaS.Application.Auth;

public sealed class ForgotPasswordRequest
{
    [Required(ErrorMessage = "Informe o e-mail.")]
    [EmailAddress(ErrorMessage = "Informe um e-mail válido.")]
    [StringLength(256, ErrorMessage = "O e-mail deve ter no máximo {1} caracteres.")]
    public string Email { get; init; } = string.Empty;
}

public sealed class ResetPasswordRequest
{
    [Required(ErrorMessage = "Link de redefinição inválido.")]
    public Guid? UserId { get; init; }

    [Required(ErrorMessage = "Link de redefinição inválido.")]
    [StringLength(2048, ErrorMessage = "Link de redefinição inválido.")]
    public string Token { get; init; } = string.Empty;

    [Required(ErrorMessage = "Informe a nova senha.")]
    [StringLength(128, MinimumLength = 10, ErrorMessage = "A senha deve ter entre {2} e {1} caracteres.")]
    public string NewPassword { get; init; } = string.Empty;
}

/// <summary>Mensagem com o link de redefinição. Contém segredo: nunca registrar em log.</summary>
public sealed record PasswordResetMessage(string Email, string FullName, Uri ResetLink, DateTime ExpiresAtUtc);

/// <summary>
/// Entrega do link de redefinição. Não há provedor de e-mail no MVP: em Development o link é
/// gravado em uma caixa de saída local (arquivo); fora dele, a entrega fica desativada.
/// </summary>
public interface IPasswordResetDelivery
{
    Task DeliverAsync(PasswordResetMessage message, CancellationToken cancellationToken);
}

public interface IPasswordResetService
{
    /// <summary>Sempre conclui sem revelar se o e-mail existe (evita enumeração de contas).</summary>
    Task RequestResetAsync(ForgotPasswordRequest request, CancellationToken cancellationToken);

    /// <summary>Troca a senha com token válido e encerra todas as sessões do usuário.</summary>
    Task ResetPasswordAsync(ResetPasswordRequest request, CancellationToken cancellationToken);
}
