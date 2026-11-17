using System.Text;

namespace PsicoSaaS.Infrastructure.FileStorage;

/// <summary>
/// Valida tipo de áudio por MIME type declarado, extensão e assinatura dos primeiros bytes
/// ("magic numbers"). As três verificações precisam concordar com um formato permitido.
/// </summary>
public static class AudioFileValidator
{
    private sealed record AudioFormat(string ContentType, string[] Extensions, string[] AcceptedMimeTypes, Func<byte[], bool> HasSignature);

    private static readonly AudioFormat[] Formats =
    [
        new("audio/webm", [".webm", ".weba"], ["audio/webm", "video/webm"], b => StartsWith(b, 0x1A, 0x45, 0xDF, 0xA3)),
        new("audio/ogg", [".ogg", ".oga", ".opus"], ["audio/ogg", "audio/opus", "application/ogg"], b => Ascii(b, 0, "OggS")),
        new("audio/mpeg", [".mp3"], ["audio/mpeg", "audio/mp3"], b => Ascii(b, 0, "ID3") || (b.Length > 1 && b[0] == 0xFF && (b[1] & 0xE0) == 0xE0)),
        new("audio/mp4", [".m4a", ".mp4", ".aac"], ["audio/mp4", "audio/x-m4a", "audio/aac", "video/mp4"], b => Ascii(b, 4, "ftyp")),
        new("audio/wav", [".wav"], ["audio/wav", "audio/x-wav", "audio/wave", "audio/vnd.wave"], b => Ascii(b, 0, "RIFF") && Ascii(b, 8, "WAVE")),
    ];

    /// <summary>
    /// Retorna o MIME type normalizado quando o arquivo é aceito; caso contrário, <c>null</c>.
    /// </summary>
    public static string? Validate(string? declaredContentType, string? fileName, byte[] header)
    {
        ArgumentNullException.ThrowIfNull(header);
        var mime = (declaredContentType ?? string.Empty).Split(';')[0].Trim().ToLowerInvariant();
        var extension = Path.GetExtension(fileName ?? string.Empty).ToLowerInvariant();

        var format = Formats.FirstOrDefault(f => f.AcceptedMimeTypes.Contains(mime) && f.Extensions.Contains(extension));
        return format is not null && format.HasSignature(header) ? format.ContentType : null;
    }

    private static bool StartsWith(byte[] bytes, params byte[] prefix) =>
        bytes.Length >= prefix.Length && bytes.AsSpan(0, prefix.Length).SequenceEqual(prefix);

    private static bool Ascii(byte[] bytes, int offset, string text) =>
        bytes.Length >= offset + text.Length && Encoding.ASCII.GetString(bytes, offset, text.Length) == text;
}
