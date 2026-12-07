using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging;
using PsicoSaaS.Application.Abstractions;

namespace PsicoSaaS.Infrastructure.Security;

/// <summary>
/// Proteção de conteúdo clínico com ASP.NET Core Data Protection. Cada tipo de conteúdo usa
/// um "purpose" próprio e versionado: um texto protegido não pode ser aberto como áudio e
/// vice-versa. Logs registram apenas o evento técnico, nunca o conteúdo.
/// </summary>
public sealed partial class ClinicalDataProtector : IClinicalDataProtector
{
    public const string ClinicalTextPurpose = "PsicoSaaS.ClinicalText.v1";
    public const string AudioFilePurpose = "PsicoSaaS.AudioFile.v1";
    public const string AttachmentPurpose = "PsicoSaaS.ClinicalAttachment.v1";

    private readonly IDataProtector _textProtector;
    private readonly IDataProtector _audioProtector;
    private readonly IDataProtector _attachmentProtector;
    private readonly ILogger<ClinicalDataProtector> _logger;

    public ClinicalDataProtector(IDataProtectionProvider provider, ILogger<ClinicalDataProtector> logger)
    {
        ArgumentNullException.ThrowIfNull(provider);
        _textProtector = provider.CreateProtector(ClinicalTextPurpose);
        _audioProtector = provider.CreateProtector(AudioFilePurpose);
        _attachmentProtector = provider.CreateProtector(AttachmentPurpose);
        _logger = logger;
    }

    public byte[] ProtectAttachment(byte[] value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return _attachmentProtector.Protect(value);
    }

    public byte[] UnprotectAttachment(byte[] protectedValue)
    {
        ArgumentNullException.ThrowIfNull(protectedValue);
        try
        {
            return _attachmentProtector.Unprotect(protectedValue);
        }
        catch (CryptographicException ex)
        {
            LogUnprotectFailed(_logger, AttachmentPurpose);
            throw new ProtectedContentUnreadableException(ex);
        }
    }

    public string ProtectText(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return _textProtector.Protect(value);
    }

    public string UnprotectText(string protectedValue)
    {
        ArgumentNullException.ThrowIfNull(protectedValue);
        try
        {
            return _textProtector.Unprotect(protectedValue);
        }
        catch (CryptographicException ex)
        {
            LogUnprotectFailed(_logger, ClinicalTextPurpose);
            throw new ProtectedContentUnreadableException(ex);
        }
    }

    public byte[] ProtectBytes(byte[] value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return _audioProtector.Protect(value);
    }

    public byte[] UnprotectBytes(byte[] protectedValue)
    {
        ArgumentNullException.ThrowIfNull(protectedValue);
        try
        {
            return _audioProtector.Unprotect(protectedValue);
        }
        catch (CryptographicException ex)
        {
            LogUnprotectFailed(_logger, AudioFilePurpose);
            throw new ProtectedContentUnreadableException(ex);
        }
    }

    [LoggerMessage(EventId = 4001, Level = LogLevel.Warning,
        Message = "Falha ao remover a proteção de conteúdo (purpose {Purpose}). Conteúdo adulterado ou chave indisponível.")]
    private static partial void LogUnprotectFailed(ILogger logger, string purpose);
}
