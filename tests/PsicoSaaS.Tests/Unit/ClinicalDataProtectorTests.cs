using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Logging.Abstractions;
using PsicoSaaS.Application.Abstractions;
using PsicoSaaS.Infrastructure.Security;

namespace PsicoSaaS.Tests.Unit;

/// <summary>
/// Usa <see cref="EphemeralDataProtectionProvider"/> (chaves em memória) para não depender do
/// key ring DPAPI da máquina. O algoritmo e o formato de payload são os mesmos da aplicação.
/// </summary>
public sealed class ClinicalDataProtectorTests
{
    private const string ClinicalText = "Paciente fictício relatou melhora do sono. Conteúdo de teste — ç, ã, é.";

    private readonly ClinicalDataProtector _protector =
        new(new EphemeralDataProtectionProvider(), NullLogger<ClinicalDataProtector>.Instance);

    [Fact]
    public void ProtectText_then_UnprotectText_returns_original_text()
    {
        var protectedText = _protector.ProtectText(ClinicalText);

        Assert.Equal(ClinicalText, _protector.UnprotectText(protectedText));
    }

    [Fact]
    public void ProtectText_output_does_not_contain_plain_text()
    {
        var protectedText = _protector.ProtectText(ClinicalText);

        Assert.DoesNotContain("melhora do sono", protectedText, StringComparison.OrdinalIgnoreCase);
        Assert.NotEqual(ClinicalText, protectedText);
    }

    [Fact]
    public void ProtectText_is_not_deterministic()
    {
        Assert.NotEqual(_protector.ProtectText(ClinicalText), _protector.ProtectText(ClinicalText));
    }

    [Fact]
    public void ProtectBytes_then_UnprotectBytes_returns_same_bytes()
    {
        var audio = new byte[64 * 1024];
        Random.Shared.NextBytes(audio);

        var protectedAudio = _protector.ProtectBytes(audio);

        Assert.NotEqual(audio, protectedAudio);
        Assert.Equal(audio, _protector.UnprotectBytes(protectedAudio));
    }

    [Fact]
    public void UnprotectText_fails_when_payload_is_tampered()
    {
        var payload = WebEncoders.Base64UrlDecode(_protector.ProtectText(ClinicalText));
        payload[^1] ^= 0x01;
        var tampered = WebEncoders.Base64UrlEncode(payload);

        Assert.Throws<ProtectedContentUnreadableException>(() => _protector.UnprotectText(tampered));
    }

    [Fact]
    public void UnprotectBytes_fails_when_payload_is_tampered()
    {
        var protectedAudio = _protector.ProtectBytes(Encoding.UTF8.GetBytes("áudio fictício"));
        protectedAudio[protectedAudio.Length / 2] ^= 0xFF;

        Assert.Throws<ProtectedContentUnreadableException>(() => _protector.UnprotectBytes(protectedAudio));
    }

    [Fact]
    public void Text_payload_cannot_be_opened_with_audio_purpose()
    {
        var textPayload = WebEncoders.Base64UrlDecode(_protector.ProtectText(ClinicalText));

        Assert.Throws<ProtectedContentUnreadableException>(() => _protector.UnprotectBytes(textPayload));
    }

    [Fact]
    public void Payload_from_another_key_ring_cannot_be_opened()
    {
        var otherEnvironment = new ClinicalDataProtector(new EphemeralDataProtectionProvider(), NullLogger<ClinicalDataProtector>.Instance);
        var protectedText = otherEnvironment.ProtectText(ClinicalText);

        Assert.Throws<ProtectedContentUnreadableException>(() => _protector.UnprotectText(protectedText));
    }

    [Fact]
    public void Unreadable_content_exception_does_not_leak_content()
    {
        var exception = Assert.Throws<ProtectedContentUnreadableException>(() => _protector.UnprotectText("invalido"));

        Assert.DoesNotContain("invalido", exception.Message, StringComparison.Ordinal);
    }
}
