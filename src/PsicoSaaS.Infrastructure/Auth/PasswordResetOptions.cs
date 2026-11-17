namespace PsicoSaaS.Infrastructure.Auth;

public sealed class PasswordResetOptions
{
    public const string SectionName = "PasswordReset";

    /// <summary><c>None</c> (padrão, nada é entregue) ou <c>DevOutbox</c> (arquivo local, apenas Development).</summary>
    public PasswordResetDeliveryMode Delivery { get; set; } = PasswordResetDeliveryMode.None;

    /// <summary>Pasta da caixa de saída local (relativa ao content root da API quando não absoluta).</summary>
    public string OutboxPath { get; set; } = Path.Combine("App_Data", "DevOutbox");

    /// <summary>Endereço do frontend usado para montar o link de redefinição.</summary>
    public Uri FrontendBaseUrl { get; set; } = new("http://localhost:4200");

    /// <summary>Validade do token de redefinição.</summary>
    public int TokenLifespanMinutes { get; set; } = 60;
}

public enum PasswordResetDeliveryMode
{
    None = 0,
    DevOutbox = 1,
}
