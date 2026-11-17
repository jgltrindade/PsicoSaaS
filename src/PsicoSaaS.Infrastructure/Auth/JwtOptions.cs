namespace PsicoSaaS.Infrastructure.Auth;

public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    /// <summary>Tamanho mínimo da chave HMAC-SHA256 (256 bits).</summary>
    public const int MinimumSigningKeyBytes = 32;

    public string Issuer { get; set; } = "PsicoSaaS";

    public string Audience { get; set; } = "PsicoSaaS.Web";

    public int AccessTokenMinutes { get; set; } = 15;

    /// <summary>Expiração por inatividade da sessão (renovada a cada uso).</summary>
    public int RefreshTokenDays { get; set; } = 7;

    /// <summary>Expiração absoluta da sessão, contada do login, mesmo com uso contínuo.</summary>
    public int SessionAbsoluteDays { get; set; } = 30;

    /// <summary>
    /// Chave de assinatura em Base64. Nunca versionada: configure via User Secrets ou
    /// variável de ambiente <c>Jwt__SigningKey</c>.
    /// </summary>
    public string SigningKey { get; set; } = string.Empty;

    public byte[] GetSigningKeyBytes() =>
        TryDecodeSigningKey(SigningKey, out var bytes)
            ? bytes
            : throw new InvalidOperationException("Jwt:SigningKey inválida.");

    public static bool TryDecodeSigningKey(string? value, out byte[] bytes)
    {
        bytes = [];
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var buffer = new byte[value.Length];
        if (!Convert.TryFromBase64String(value, buffer, out var written) || written < MinimumSigningKeyBytes)
        {
            return false;
        }

        bytes = buffer[..written];
        return true;
    }
}
