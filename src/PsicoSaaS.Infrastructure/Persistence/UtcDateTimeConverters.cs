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

internal sealed class NullableUtcDateTimeConverter()
    : ValueConverter<DateTime?, DateTime?>(
        value => value.HasValue ? UtcDateTimeConverter.ToUtc(value.Value) : value,
        value => value.HasValue ? DateTime.SpecifyKind(value.Value, DateTimeKind.Utc) : value);
