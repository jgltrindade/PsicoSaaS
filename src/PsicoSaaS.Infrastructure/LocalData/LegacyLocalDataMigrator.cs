using Microsoft.Extensions.Logging;

namespace PsicoSaaS.Infrastructure.LocalData;

/// <summary>Locais usados até a Fase 7 (dentro do código-fonte e na pasta compartilhada do ASP.NET).</summary>
public sealed record LegacyLocalDataLocations(string AudioDirectory, string OutboxDirectory, string KeysDirectory)
{
    public static LegacyLocalDataLocations Default(string contentRootPath) => new(
        Path.Combine(contentRootPath, "App_Data", "EncryptedAudio"),
        Path.Combine(contentRootPath, "App_Data", "DevOutbox"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ASP.NET", "DataProtection-Keys"));
}

public sealed record LegacyMigrationResult(int KeysCopied, int AudioFilesMoved, int OutboxFilesMoved)
{
    public bool HasChanges => KeysCopied + AudioFilesMoved + OutboxFilesMoved > 0;
}

/// <summary>
/// Migração única e idempotente para <see cref="LocalDataPaths"/>:
/// <list type="bullet">
/// <item>Chaves: <b>copia</b> o key ring da pasta padrão do ASP.NET (compartilhada com outros apps)
/// somente se a pasta nova ainda não tiver chaves — sem elas, dados já cifrados ficariam ilegíveis.</item>
/// <item>Áudios e caixa de saída: <b>move</b> os arquivos de <c>App_Data</c> do projeto, sem sobrescrever.</item>
/// </list>
/// Deve rodar antes do primeiro uso do Data Protection (o key ring é carregado sob demanda).
/// </summary>
public sealed partial class LegacyLocalDataMigrator(LocalDataPaths paths, ILogger<LegacyLocalDataMigrator> logger)
{
    public LegacyMigrationResult Migrate(LegacyLocalDataLocations legacy)
    {
        ArgumentNullException.ThrowIfNull(legacy);

        var result = new LegacyMigrationResult(
            CopyKeys(legacy.KeysDirectory),
            MoveFiles(legacy.AudioDirectory, paths.Audio, "*.bin"),
            MoveFiles(legacy.OutboxDirectory, paths.Outbox, "*.txt"));

        if (result.HasChanges)
        {
            LogMigrated(logger, result.KeysCopied, result.AudioFilesMoved, result.OutboxFilesMoved, paths.Root);
        }

        return result;
    }

    private int CopyKeys(string legacyDirectory)
    {
        if (HasFiles(paths.Keys, "key-*.xml") || !HasFiles(legacyDirectory, "key-*.xml"))
        {
            return 0;
        }

        Directory.CreateDirectory(paths.Keys);
        var copied = 0;
        foreach (var source in Directory.EnumerateFiles(legacyDirectory, "key-*.xml"))
        {
            var target = Path.Combine(paths.Keys, Path.GetFileName(source));
            if (!File.Exists(target))
            {
                File.Copy(source, target);
                copied++;
            }
        }

        return copied;
    }

    private static int MoveFiles(string sourceDirectory, string targetDirectory, string pattern)
    {
        if (!HasFiles(sourceDirectory, pattern) || SamePath(sourceDirectory, targetDirectory))
        {
            return 0;
        }

        Directory.CreateDirectory(targetDirectory);
        var moved = 0;
        foreach (var source in Directory.EnumerateFiles(sourceDirectory, pattern))
        {
            var target = Path.Combine(targetDirectory, Path.GetFileName(source));
            if (!File.Exists(target))
            {
                File.Move(source, target);
                moved++;
            }
        }

        DeleteIfEmpty(sourceDirectory);
        DeleteIfEmpty(Path.GetDirectoryName(sourceDirectory));
        return moved;
    }

    private static bool HasFiles(string directory, string pattern) =>
        Directory.Exists(directory) && Directory.EnumerateFiles(directory, pattern).Any();

    private static bool SamePath(string a, string b) =>
        string.Equals(Path.GetFullPath(a).TrimEnd('\\', '/'), Path.GetFullPath(b).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);

    private static void DeleteIfEmpty(string? directory)
    {
        if (directory is not null && Directory.Exists(directory) && !Directory.EnumerateFileSystemEntries(directory).Any())
        {
            Directory.Delete(directory);
        }
    }

    [LoggerMessage(EventId = 5001, Level = LogLevel.Warning,
        Message = "Dados locais migrados para {Root}: {Keys} chave(s) copiada(s), {Audio} áudio(s) e {Outbox} mensagem(ns) movido(s).")]
    private static partial void LogMigrated(ILogger logger, int keys, int audio, int outbox, string root);
}
