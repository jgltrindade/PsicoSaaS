namespace PsicoSaaS.Infrastructure.FileStorage;

public sealed class AudioStorageOptions
{
    public const string SectionName = "AudioStorage";

    /// <summary>Limite padrão de 25 MB por arquivo (configurável).</summary>
    public const long DefaultMaxSizeBytes = 25L * 1024 * 1024;

    /// <summary>
    /// Pasta privada (fora do wwwroot). Relativa ao content root da API quando não absoluta.
    /// Ignorada pelo Git (<c>**/App_Data/</c>).
    /// </summary>
    public string RootPath { get; set; } = Path.Combine("App_Data", "EncryptedAudio");

    public long MaxSizeBytes { get; set; } = DefaultMaxSizeBytes;
}
