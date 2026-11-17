using Microsoft.Extensions.Configuration;

namespace PsicoSaaS.Infrastructure.LocalData;

/// <summary>
/// Pastas de dados locais da aplicação, sempre <b>fora do repositório</b>: por padrão
/// <c>%LOCALAPPDATA%\PsicoSaaS</c>, no perfil do mesmo usuário Windows cujas chaves DPAPI
/// protegem o key ring. Assim um <c>git clean</c> ou a exclusão da pasta do código não apaga
/// chaves, áudios nem a caixa de saída, e o backup tem um único ponto de partida.
/// </summary>
/// <param name="Root">Raiz dos dados locais (<c>LocalData:RootPath</c>).</param>
/// <param name="Keys">Key ring do Data Protection (XML cifrado por DPAPI).</param>
/// <param name="Audio">Áudios criptografados (<c>AudioStorage:RootPath</c> pode sobrescrever).</param>
/// <param name="Outbox">Caixa de saída de e-mails simulados (<c>Email:OutboxPath</c> pode sobrescrever).</param>
public sealed record LocalDataPaths(string Root, string Keys, string Audio, string Outbox)
{
    public const string SectionName = "LocalData";

    public static string DefaultRoot =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PsicoSaaS");

    public static LocalDataPaths FromConfiguration(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var root = Absolute(configuration[$"{SectionName}:RootPath"], "LocalData:RootPath") ?? DefaultRoot;
        return new LocalDataPaths(
            root,
            Path.Combine(root, "DataProtection-Keys"),
            Absolute(configuration["AudioStorage:RootPath"], "AudioStorage:RootPath") ?? Path.Combine(root, "EncryptedAudio"),
            Absolute(configuration["Email:OutboxPath"], "Email:OutboxPath") ?? Path.Combine(root, "DevOutbox"));
    }

    /// <summary>
    /// Caminhos relativos são recusados: seriam resolvidos dentro da pasta do código, justamente
    /// o que esta classe evita.
    /// </summary>
    private static string? Absolute(string? value, string key)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (!Path.IsPathFullyQualified(value))
        {
            throw new InvalidOperationException(
                $"{key} deve ser um caminho absoluto fora do repositório (ex.: C:\\Dados\\PsicoSaaS). Valor relativo recebido.");
        }

        return Path.GetFullPath(value);
    }
}
