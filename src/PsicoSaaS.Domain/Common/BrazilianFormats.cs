namespace PsicoSaaS.Domain.Common;

/// <summary>Normalização e validação de formatos brasileiros (CPF e telefone).</summary>
public static class BrazilianFormats
{
    /// <summary>
    /// Normaliza CPF para 11 dígitos e valida os dígitos verificadores.
    /// Rejeita sequências repetidas (ex.: 111.111.111-11).
    /// </summary>
    public static bool TryNormalizeCpf(string? value, out string cpf)
    {
        cpf = Digits(value);
        if (cpf.Length != 11 || cpf.Distinct().Count() == 1)
        {
            return false;
        }

        return CpfCheckDigit(cpf, 9) == cpf[9] - '0' && CpfCheckDigit(cpf, 10) == cpf[10] - '0';
    }

    /// <summary>
    /// Normaliza telefone brasileiro para DDD + número (10 ou 11 dígitos), removendo
    /// formatação e o código do país (55) quando informado.
    /// </summary>
    public static bool TryNormalizePhone(string? value, out string phone)
    {
        phone = Digits(value);
        if (phone.StartsWith("55", StringComparison.Ordinal) && phone.Length is 12 or 13)
        {
            phone = phone[2..];
        }

        // DDD válido não começa com 0.
        return phone.Length is 10 or 11 && phone[0] != '0';
    }

    public static string Digits(string? value) =>
        string.IsNullOrEmpty(value) ? string.Empty : new string(value.Where(char.IsAsciiDigit).ToArray());

    private static int CpfCheckDigit(string cpf, int length)
    {
        var sum = 0;
        for (var i = 0; i < length; i++)
        {
            sum += (cpf[i] - '0') * (length + 1 - i);
        }

        var remainder = sum % 11;
        return remainder < 2 ? 0 : 11 - remainder;
    }
}
