using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PsicoSaaS.Application.Abstractions;
using PsicoSaaS.Application.Auditing;
using PsicoSaaS.Application.Auth;
using PsicoSaaS.Domain.Exceptions;
using PsicoSaaS.Infrastructure.Email;
using PsicoSaaS.Infrastructure.Identity;
using PsicoSaaS.Infrastructure.Persistence;

namespace PsicoSaaS.Infrastructure.Auth;

/// <summary>
/// Redefinição de senha com o token do Identity (DataProtectorTokenProvider, protegido pelas chaves
/// DPAPI). O token só aparece no link entregue por <see cref="IEmailDelivery"/>: nunca na
/// resposta HTTP nem em logs. A redefinição atualiza o security stamp, invalidando tokens anteriores,
/// e revoga todos os refresh tokens ativos do usuário.
/// </summary>
public sealed partial class PasswordResetService(
    AppDbContext db,
    UserManager<ApplicationUser> userManager,
    IEmailDelivery emailDelivery,
    IOptions<PasswordResetOptions> options,
    IOptions<EmailOptions> emailOptions,
    PasswordAttemptGuard passwordGuard,
    ISecurityEventRecorder securityEvents,
    TimeProvider timeProvider,
    ILogger<PasswordResetService> logger) : IPasswordResetService
{
    public const string RevocationReason = "password-reset";
    private const string InvalidLinkMessage = "Link de redefinição inválido ou expirado. Solicite um novo.";

    public async Task RequestResetAsync(ForgotPasswordRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var email = request.Email.Trim();
        var user = await userManager.FindByEmailAsync(email);
        await securityEvents.RecordAsync(new SecurityEventEntry(
            SecurityEventTypes.PasswordResetRequested, user?.Id, Email: email, Details: user is null ? "E-mail não cadastrado (nada enviado)." : null), cancellationToken);
        if (user is null)
        {
            LogResetRequestedForUnknownEmail(logger);
            return;
        }

        var token = await userManager.GeneratePasswordResetTokenAsync(user);
        var encodedToken = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));
        var link = emailOptions.Value.FrontendLink("redefinir-senha", $"uid={user.Id}&token={encodedToken}");
        var expiresAt = timeProvider.GetUtcNow().UtcDateTime.AddMinutes(options.Value.TokenLifespanMinutes);

        var body = new StringBuilder()
            .AppendLine(CultureInfo.InvariantCulture, $"Olá, {user.FullName}.")
            .AppendLine()
            .AppendLine("Recebemos um pedido para redefinir sua senha. Abra o link abaixo para escolher uma nova senha:")
            .AppendLine(link.ToString())
            .AppendLine()
            .AppendLine(CultureInfo.InvariantCulture, $"O link expira em {expiresAt:yyyy-MM-dd HH:mm} (UTC) e só pode ser usado uma vez.")
            .Append("Se você não fez esse pedido, ignore esta mensagem.")
            .ToString();
        await emailDelivery.SendAsync(new EmailMessage(user.Email!, "Redefinição de senha - PsicoSaaS", body), cancellationToken);
        LogResetRequested(logger, user.Id);
    }

    public async Task ResetPasswordAsync(ResetPasswordRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var user = await userManager.FindByIdAsync(request.UserId!.Value.ToString());
        if (user is null)
        {
            await RecordFailureAsync(null, "Usuário do link não encontrado.", cancellationToken);
            throw new BusinessRuleException("auth.reset-invalid", InvalidLinkMessage);
        }

        string token;
        try
        {
            token = Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(request.Token));
        }
        catch (FormatException)
        {
            await RecordFailureAsync(user.Id, "Token em formato inválido.", cancellationToken);
            throw new BusinessRuleException("auth.reset-invalid", InvalidLinkMessage);
        }

        var result = await userManager.ResetPasswordAsync(user, token, request.NewPassword);
        if (!result.Succeeded)
        {
            var invalidToken = result.Errors.Any(e => e.Code == nameof(IdentityErrorDescriber.InvalidToken));
            await RecordFailureAsync(user.Id, invalidToken ? "Token inválido, expirado ou já usado." : "Nova senha fora da política.", cancellationToken);
            throw invalidToken
                ? new BusinessRuleException("auth.reset-invalid", InvalidLinkMessage)
                : new BusinessRuleException("auth.reset-password", string.Join(" ", result.Errors.Select(e => e.Description).Distinct()));
        }

        // Quem redefiniu a senha comprovou posse do e-mail: libera um eventual bloqueio por tentativas.
        await userManager.SetLockoutEndDateAsync(user, null);
        await userManager.ResetAccessFailedCountAsync(user);
        passwordGuard.ResetAccount(user.Email!);

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var activeTokens = await db.RefreshTokens
            .Where(t => t.UserId == user.Id && t.RevokedAtUtc == null)
            .ToListAsync(cancellationToken);
        foreach (var refreshToken in activeTokens)
        {
            refreshToken.Revoke(now, RevocationReason);
        }

        await db.SaveChangesAsync(cancellationToken);
        LogPasswordReset(logger, user.Id, activeTokens.Count);
        await securityEvents.RecordAsync(new SecurityEventEntry(
            SecurityEventTypes.PasswordResetCompleted, user.Id, Details: $"{activeTokens.Select(t => t.FamilyId).Distinct().Count()} sessão(ões) encerrada(s)."), cancellationToken);
    }

    private Task RecordFailureAsync(Guid? userId, string details, CancellationToken cancellationToken) =>
        securityEvents.RecordAsync(new SecurityEventEntry(SecurityEventTypes.PasswordResetFailed, userId, Details: details), cancellationToken);

    [LoggerMessage(EventId = 2101, Level = LogLevel.Information,
        Message = "Redefinição de senha solicitada para e-mail não cadastrado (resposta idêntica à de contas existentes).")]
    private static partial void LogResetRequestedForUnknownEmail(ILogger logger);

    [LoggerMessage(EventId = 2102, Level = LogLevel.Information,
        Message = "Link de redefinição de senha gerado para o usuário {UserId}.")]
    private static partial void LogResetRequested(ILogger logger, Guid userId);

    [LoggerMessage(EventId = 2103, Level = LogLevel.Information,
        Message = "Senha redefinida para o usuário {UserId}; {RevokedSessions} sessão(ões) encerrada(s).")]
    private static partial void LogPasswordReset(ILogger logger, Guid userId, int revokedSessions);
}
