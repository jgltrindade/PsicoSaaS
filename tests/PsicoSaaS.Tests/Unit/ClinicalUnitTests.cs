using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using PsicoSaaS.Domain.Entities;
using PsicoSaaS.Domain.Exceptions;
using PsicoSaaS.Infrastructure.FileStorage;
using PsicoSaaS.Infrastructure.Security;

namespace PsicoSaaS.Tests.Unit;

public sealed class ClinicalRecordDomainTests
{
    private static readonly DateTime Now = new(2026, 11, 16, 12, 0, 0, DateTimeKind.Utc);

    private static ClinicalRecord NewDraft() => new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "protegido-v1", Now);

    [Fact]
    public void Draft_can_be_updated_and_finalized_once()
    {
        var record = NewDraft();
        record.UpdateDraft("protegido-v2", "notas-protegidas", Now.AddMinutes(5));
        record.Finalize(Now.AddMinutes(10));

        Assert.Equal(ClinicalRecordStatus.Finalized, record.Status);
        Assert.Equal("protegido-v2", record.ContentProtected);
        Assert.Equal("notas-protegidas", record.NextSessionNotesProtected);
        Assert.Equal(Now.AddMinutes(10), record.FinalizedAtUtc);
        Assert.Throws<BusinessRuleException>(() => record.UpdateDraft("protegido-v3", null, Now));
        Assert.Throws<BusinessRuleException>(() => record.Finalize(Now));
    }

    [Fact]
    public void Addendum_requires_finalized_record_and_keeps_original_content()
    {
        var record = NewDraft();
        Assert.Throws<BusinessRuleException>(() => record.AddAddendum(record.AuthorUserId, "conteudo", "motivo", Now));

        record.Finalize(Now);
        var addendum = record.AddAddendum(record.AuthorUserId, "adendo-protegido", "motivo-protegido", Now.AddDays(1));

        Assert.Single(record.Addenda);
        Assert.Equal(record.Id, addendum.ClinicalRecordId);
        Assert.Equal(record.OrganizationId, addendum.OrganizationId);
        Assert.Equal("protegido-v1", record.ContentProtected);
    }
}

public sealed class AudioFileValidatorTests
{
    private static readonly byte[] WebmHeader = [0x1A, 0x45, 0xDF, 0xA3, 0x9F, 0x42, 0x86, 0x81];
    private static readonly byte[] WavHeader = Encoding.ASCII.GetBytes("RIFF\0\0\0\0WAVEfmt ");

    [Theory]
    [InlineData("audio/webm;codecs=opus", "gravacao.webm")]
    [InlineData("audio/webm", "audio.WEBM")]
    public void Accepts_webm_from_media_recorder(string contentType, string fileName)
    {
        Assert.Equal("audio/webm", AudioFileValidator.Validate(contentType, fileName, WebmHeader));
    }

    [Fact]
    public void Accepts_wav_and_normalizes_mime_type()
    {
        Assert.Equal("audio/wav", AudioFileValidator.Validate("audio/x-wav", "sessao.wav", WavHeader));
    }

    [Theory]
    [InlineData("audio/webm", "documento.pdf")]
    [InlineData("application/pdf", "audio.webm")]
    [InlineData("audio/mpeg", "audio.webm")]
    public void Rejects_mismatched_mime_type_or_extension(string contentType, string fileName)
    {
        Assert.Null(AudioFileValidator.Validate(contentType, fileName, WebmHeader));
    }

    [Fact]
    public void Rejects_file_whose_content_does_not_match_the_declared_format()
    {
        var textRenamedAsAudio = Encoding.UTF8.GetBytes("texto qualquer renomeado");

        Assert.Null(AudioFileValidator.Validate("audio/webm", "falso.webm", textRenamedAsAudio));
        Assert.Null(AudioFileValidator.Validate("audio/wav", "falso.wav", WebmHeader));
    }
}

public sealed class DpapiKeyProtectionTests
{
    /// <summary>
    /// Demonstra a configuração usada pela API: chaves do Data Protection protegidas em repouso
    /// por DPAPI. Usa uma pasta temporária apenas para inspecionar o XML da chave.
    /// </summary>
    [Fact]
    public void Keys_are_encrypted_at_rest_with_dpapi_and_round_trip_works()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Skip("DPAPI está disponível apenas no Windows.");
            return;
        }

        var keyDirectory = Directory.CreateTempSubdirectory("psicosaas-dpapi-");
        try
        {
            var services = new ServiceCollection();
            services.AddDataProtection()
                .SetApplicationName("PsicoSaaS")
                .PersistKeysToFileSystem(keyDirectory)
                .ProtectKeysWithDpapi();

            using var provider = services.BuildServiceProvider();
            var protector = new ClinicalDataProtector(provider.GetRequiredService<IDataProtectionProvider>(), NullLogger<ClinicalDataProtector>.Instance);

            var protectedText = protector.ProtectText("Evolução fictícia");
            Assert.Equal("Evolução fictícia", protector.UnprotectText(protectedText));

            var keyXml = File.ReadAllText(Assert.Single(keyDirectory.GetFiles("key-*.xml")).FullName);
            Assert.Contains("DpapiXmlDecryptor", keyXml, StringComparison.Ordinal);
            Assert.Contains("encryptedSecret", keyXml, StringComparison.Ordinal);
            Assert.DoesNotContain("<masterKey", keyXml, StringComparison.Ordinal);
        }
        finally
        {
            keyDirectory.Delete(recursive: true);
        }
    }
}
