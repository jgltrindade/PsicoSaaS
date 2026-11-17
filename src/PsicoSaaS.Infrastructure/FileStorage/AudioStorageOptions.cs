namespace PsicoSaaS.Infrastructure.FileStorage;

public sealed class AudioStorageOptions
{
    public const string SectionName = "AudioStorage";

    /// <summary>Limite padrão de 25 MB por arquivo (configurável).</summary>
    public const long DefaultMaxSizeBytes = 25L * 1024 * 1024;

    // A pasta vem de LocalDataPaths.Audio (AudioStorage:RootPath, absoluto, ou %LOCALAPPDATA%\PsicoSaaS\EncryptedAudio).

    public long MaxSizeBytes { get; set; } = DefaultMaxSizeBytes;
}
