namespace PsicoSaaS.Application.Abstractions;

/// <summary>
/// Proteção de conteúdo clínico (texto e áudio) com ASP.NET Core Data Protection.
/// Falhas de descriptografia lançam <see cref="ProtectedContentUnreadableException"/>,
/// nunca retornam conteúdo parcial.
/// </summary>
public interface IClinicalDataProtector
{
    string ProtectText(string value);

    string UnprotectText(string protectedValue);

    byte[] ProtectBytes(byte[] value);

    byte[] UnprotectBytes(byte[] protectedValue);

    /// <summary>Anexos clínicos que não são áudio (imagens do mapa mental), com purpose próprio.</summary>
    byte[] ProtectAttachment(byte[] value);

    byte[] UnprotectAttachment(byte[] protectedValue);
}

/// <summary>
/// O conteúdo protegido não pôde ser lido (adulteração, chave ausente ou de outro ambiente).
/// A mensagem é genérica de propósito: não inclui conteúdo nem detalhes criptográficos.
/// </summary>
public sealed class ProtectedContentUnreadableException : Exception
{
    public ProtectedContentUnreadableException()
        : base("O conteúdo protegido não pôde ser lido neste ambiente.")
    {
    }

    public ProtectedContentUnreadableException(Exception innerException)
        : base("O conteúdo protegido não pôde ser lido neste ambiente.", innerException)
    {
    }
}
