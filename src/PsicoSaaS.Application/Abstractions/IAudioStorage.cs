namespace PsicoSaaS.Application.Abstractions;

/// <summary>
/// Armazenamento privado de áudio. A implementação criptografa os bytes antes de gravar e
/// descriptografa ao ler; quem chama nunca lida com caminhos físicos.
/// </summary>
public interface IAudioStorage
{
    /// <summary>Protege e grava o áudio; retorna a chave lógica (GUID aleatório).</summary>
    Task<Guid> SaveAsync(byte[] audio, CancellationToken cancellationToken);

    /// <summary>Lê e descriptografa. Lança <see cref="ProtectedContentUnreadableException"/> se o conteúdo não puder ser aberto.</summary>
    Task<byte[]> ReadAsync(Guid storageKey, CancellationToken cancellationToken);

    Task DeleteAsync(Guid storageKey, CancellationToken cancellationToken);
}

/// <summary>
/// Ponto de extensão para transcrição de áudio. No MVP não há implementação que envie dados a
/// terceiros: a implementação registrada informa que o recurso está desativado. Qualquer integração
/// futura exige avaliação de privacidade (retenção, treinamento, local de processamento, contratos).
/// </summary>
public interface ITranscriptionService
{
    bool IsEnabled { get; }

    Task<string> TranscribeAsync(byte[] audio, string contentType, CancellationToken cancellationToken);
}
