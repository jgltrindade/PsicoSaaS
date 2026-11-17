namespace PsicoSaaS.Infrastructure.Email;

public sealed class EmailOptions
{
    public const string SectionName = "Email";

    /// <summary><c>None</c> (padrão, nada é entregue) ou <c>DevOutbox</c> (arquivo local, apenas em Development).</summary>
    public EmailDeliveryMode Delivery { get; set; } = EmailDeliveryMode.None;

    /// <summary>Endereço do frontend usado nos links (convite, redefinição de senha).</summary>
    public Uri FrontendBaseUrl { get; set; } = new("http://localhost:4200");

    // A pasta da caixa de saída vem de LocalDataPaths.Outbox (Email:OutboxPath, absoluto, ou %LOCALAPPDATA%\PsicoSaaS\DevOutbox).

    /// <summary>Monta um link do frontend preservando um eventual subcaminho da base (ex.: /app/).</summary>
    public Uri FrontendLink(string relativePath, string query)
    {
        var baseText = FrontendBaseUrl.ToString();
        var normalizedBase = new Uri(baseText.EndsWith('/') ? baseText : baseText + "/");
        return new Uri(normalizedBase, $"{relativePath.TrimStart('/')}?{query}");
    }
}

public enum EmailDeliveryMode
{
    None = 0,
    DevOutbox = 1,
}
