using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace PsicoSaaS.Infrastructure.Persistence;

/// <summary>
/// Garante que datas sejam gravadas em UTC e lidas com <see cref="DateTimeKind.Utc"/>.
/// O MySQL não guarda o "Kind"; sem o conversor, os valores voltariam como Unspecified.
/// </summary>
internal sealed class UtcDateTimeConverter()
    : ValueConverter<DateTime, DateTime>(
        value => ToUtc(value),
        value => DateTime.SpecifyKind(value, DateTimeKind.Utc))
{
    internal static DateTime ToUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
    };
}

/// <summary>
/// O MySql.EntityFrameworkCore grava <see cref="DateOnly"/>, mas o leitor do MySql.Data devolve
/// <see cref="DateTime"/> para colunas <c>date</c> e a leitura falha com InvalidCastException.
/// O conversor faz a ponte mantendo a coluna como <c>date</c> (ver ADR-001).
/// </summary>
internal sealed class DateOnlyConverter()
    : ValueConverter<DateOnly, DateTime>(
        value => value.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified),
        value => DateOnly.FromDateTime(value));

internal sealed class NullableUtcDateTimeConverter()
    : ValueConverter<DateTime?, DateTime?>(
        value => value.HasValue ? UtcDateTimeConverter.ToUtc(value.Value) : value,
        value => value.HasValue ? DateTime.SpecifyKind(value.Value, DateTimeKind.Utc) : value);
