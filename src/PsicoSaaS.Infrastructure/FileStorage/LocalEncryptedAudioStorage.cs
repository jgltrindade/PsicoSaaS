using PsicoSaaS.Application.Abstractions;
using PsicoSaaS.Infrastructure.LocalData;

namespace PsicoSaaS.Infrastructure.FileStorage;

/// <summary>
/// Grava áudio criptografado (Data Protection, purpose PsicoSaaS.AudioFile.v1) na pasta de dados
/// locais (fora do repositório, ver <see cref="LocalDataPaths"/>). O nome do arquivo é o GUID da
/// chave lógica — nunca um dado do paciente — e a gravação é atômica (arquivo temporário + rename).
/// </summary>
public sealed class LocalEncryptedAudioStorage : IAudioStorage
{
    private readonly IClinicalDataProtector _protector;
    private readonly string _rootPath;

    public LocalEncryptedAudioStorage(IClinicalDataProtector protector, LocalDataPaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        _protector = protector;
        _rootPath = paths.Audio;
    }

    public async Task<Guid> SaveAsync(byte[] audio, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(audio);
        Directory.CreateDirectory(_rootPath);

        var storageKey = Guid.NewGuid();
        var finalPath = PathFor(storageKey);
        var tempPath = finalPath + ".tmp";

        await File.WriteAllBytesAsync(tempPath, _protector.ProtectBytes(audio), cancellationToken);
        File.Move(tempPath, finalPath);
        return storageKey;
    }

    public async Task<byte[]> ReadAsync(Guid storageKey, CancellationToken cancellationToken)
    {
        var path = PathFor(storageKey);
        if (!File.Exists(path))
        {
            throw new FileNotFoundException("Arquivo de áudio não encontrado no armazenamento local.");
        }

        return _protector.UnprotectBytes(await File.ReadAllBytesAsync(path, cancellationToken));
    }

    public Task DeleteAsync(Guid storageKey, CancellationToken cancellationToken)
    {
        var path = PathFor(storageKey);
        if (File.Exists(path))
        {
            File.Delete(path);
        }

        return Task.CompletedTask;
    }

    /// <summary>Caminho derivado só do GUID (formato N): não há como injetar diretórios.</summary>
    internal string PathFor(Guid storageKey) => Path.Combine(_rootPath, $"{storageKey:N}.bin");
}
