using System.Net;
using System.Net.Sockets;

namespace PsicoSaaS.Infrastructure.Auth;

/// <summary>
/// Minimização de dados do cliente: o IP é gravado mascarado (sessões e auditoria) e o navegador é
/// resumido para exibição ("Chrome no Windows"). Suficiente para reconhecer um aparelho, sem
/// guardar o endereço completo.
/// </summary>
public static class ClientInfo
{
    /// <summary>IPv4: último octeto oculto (192.168.0.x). IPv6: só o prefixo /48. Loopback é mantido.</summary>
    public static string? MaskIp(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || !IPAddress.TryParse(value, out var address))
        {
            return null;
        }

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (IPAddress.IsLoopback(address))
        {
            return address.ToString();
        }

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var bytes = address.GetAddressBytes();
            return $"{bytes[0]}.{bytes[1]}.{bytes[2]}.x";
        }

        var groups = address.ToString().Split(':');
        return string.Join(':', groups.Take(3)) + ":…";
    }

    /// <summary>Resumo legível do User-Agent (navegador e sistema), sem versão.</summary>
    public static string DescribeUserAgent(string? userAgent)
    {
        if (string.IsNullOrWhiteSpace(userAgent))
        {
            return "Navegador desconhecido";
        }

        var browser =
            userAgent.Contains("Edg/", StringComparison.Ordinal) ? "Edge"
            : userAgent.Contains("OPR/", StringComparison.Ordinal) ? "Opera"
            : userAgent.Contains("Firefox/", StringComparison.Ordinal) ? "Firefox"
            : userAgent.Contains("Chrome/", StringComparison.Ordinal) ? "Chrome"
            : userAgent.Contains("Safari/", StringComparison.Ordinal) ? "Safari"
            : "Outro navegador";

        var system =
            userAgent.Contains("Windows", StringComparison.Ordinal) ? "Windows"
            : userAgent.Contains("Android", StringComparison.Ordinal) ? "Android"
            : userAgent.Contains("iPhone", StringComparison.Ordinal) || userAgent.Contains("iPad", StringComparison.Ordinal) ? "iOS"
            : userAgent.Contains("Mac OS X", StringComparison.Ordinal) ? "macOS"
            : userAgent.Contains("Linux", StringComparison.Ordinal) ? "Linux"
            : null;

        return system is null ? browser : $"{browser} no {system}";
    }
}
