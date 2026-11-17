namespace PsicoSaaS.Infrastructure.Auth;

public sealed class PasswordResetOptions
{
    public const string SectionName = "PasswordReset";

    /// <summary>Validade do token de redefinição. A entrega do link segue <c>Email:Delivery</c>.</summary>
    public int TokenLifespanMinutes { get; set; } = 60;
}
