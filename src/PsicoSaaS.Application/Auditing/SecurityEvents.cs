namespace PsicoSaaS.Application.Auditing;

/// <summary>Tipos de evento de segurança (valores gravados; rótulos ficam no frontend).</summary>
public static class SecurityEventTypes
{
    public const string LoginFailed = "auth.login.failed";
    public const string LoginBlocked = "auth.login.blocked";
    public const string Logout = "auth.logout";
    public const string RefreshReuseDetected = "auth.refresh.reuse-detected";
    public const string PasswordResetRequested = "auth.password-reset.requested";
    public const string PasswordResetCompleted = "auth.password-reset.completed";
    public const string PasswordResetFailed = "auth.password-reset.failed";
    public const string PasswordChanged = "auth.password.changed";
    public const string PasswordChangeFailed = "auth.password.change-failed";
    public const string SessionRevoked = "auth.session.revoked";
    public const string OtherSessionsRevoked = "auth.sessions.revoked-others";
    public const string InvitationAcceptFailed = "team.invitation.accept-failed";
    public const string AccessDenied = "access.denied";
    public const string CrossTenantAttempt = "access.cross-tenant";

    public static IReadOnlyList<string> All { get; } =
    [
        LoginFailed, LoginBlocked, Logout, RefreshReuseDetected, PasswordResetRequested, PasswordResetCompleted,
        PasswordResetFailed, PasswordChanged, PasswordChangeFailed, SessionRevoked, OtherSessionsRevoked,
        InvitationAcceptFailed, AccessDenied, CrossTenantAttempt,
    ];
}

/// <summary>Evento a registrar. <see cref="Details"/> deve ser texto técnico curto, sem segredos nem dados clínicos.</summary>
public sealed record SecurityEventEntry(string EventType, Guid? UserId = null, Guid? OrganizationId = null, string? Email = null, string? Details = null);

/// <summary>
/// Registra eventos de segurança de forma independente da operação em curso: o evento persiste mesmo que a
/// requisição termine em erro (ex.: login recusado). Falhas ao gravar não interrompem a requisição.
/// </summary>
public interface ISecurityEventRecorder
{
    Task RecordAsync(SecurityEventEntry entry, CancellationToken cancellationToken = default);
}
