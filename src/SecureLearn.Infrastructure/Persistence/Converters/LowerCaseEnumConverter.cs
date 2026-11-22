using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace SecureLearn.Infrastructure.Persistence.Converters;

/// <summary>
/// Stores an enum as lower-case text (<c>Draft</c> becomes <c>'draft'</c>) so the database values match the schema
/// in the proposal and the CHECK constraints.
/// </summary>
internal sealed class LowerCaseEnumConverter<TEnum>()
    : ValueConverter<TEnum, string>(
        v => v.ToString().ToLowerInvariant(),
        v => Enum.Parse<TEnum>(v, true))
    where TEnum : struct, Enum;
