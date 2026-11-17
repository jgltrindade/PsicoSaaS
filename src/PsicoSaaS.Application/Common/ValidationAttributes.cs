using System.ComponentModel.DataAnnotations;
using PsicoSaaS.Domain.Common;

namespace PsicoSaaS.Application.Common;

/// <summary>CPF opcional: quando informado, deve ter dígitos verificadores válidos.</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class CpfAttribute : ValidationAttribute
{
    public CpfAttribute()
        : base("Informe um CPF válido.")
    {
    }

    public override bool IsValid(object? value) =>
        value is null || (value is string text && (string.IsNullOrWhiteSpace(text) || BrazilianFormats.TryNormalizeCpf(text, out _)));
}

/// <summary>Telefone brasileiro com DDD (10 ou 11 dígitos), com ou sem formatação e código 55.</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class BrazilianPhoneAttribute : ValidationAttribute
{
    public BrazilianPhoneAttribute()
        : base("Informe um telefone válido com DDD.")
    {
    }

    public override bool IsValid(object? value) =>
        value is null || (value is string text && (string.IsNullOrWhiteSpace(text) || BrazilianFormats.TryNormalizePhone(text, out _)));
}

/// <summary>Data de nascimento plausível: não futura e posterior a 1900.</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class BirthDateAttribute : ValidationAttribute
{
    private static readonly DateOnly Minimum = new(1900, 1, 1);

    public BirthDateAttribute()
        : base("Informe uma data de nascimento válida.")
    {
    }

    public override bool IsValid(object? value) =>
        value is null || (value is DateOnly date && date >= Minimum && date <= DateOnly.FromDateTime(DateTime.UtcNow));
}
