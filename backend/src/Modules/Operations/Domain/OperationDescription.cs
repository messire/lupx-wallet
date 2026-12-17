using LupexWallet.SharedKernel;

namespace LupexWallet.Operations.Domain;

/// <summary>
/// The optional description of an income or an expense (issue #130): free text that says what exactly was bought or
/// received («Guinness Draught» in «Пиво»), never a category. Normalized the same way on every write: whitespace is
/// trimmed at both ends (<see cref="string.Trim()"/>), an empty result is null; at most <see cref="MaxLength"/>
/// characters, counted as Unicode code points (a surrogate pair is one character) — the same unit as PostgreSQL
/// <c>varchar(255)</c> / <c>char_length</c> and the client (<c>[...text].length</c>). Longer text is rejected, never
/// cut. A lone surrogate is not a character and is rejected too (it cannot be stored as UTF-8).
/// </summary>
public static class OperationDescription
{
    public const int MaxLength = 255;

    /// <summary>Trims, maps empty to null and checks the length; throws <see cref="OperationDescriptionInvalidException"/>.</summary>
    public static string? Normalize(string? value)
    {
        if (value is null)
        {
            return null;
        }

        var trimmed = value.Trim();
        if (trimmed.Length == 0)
        {
            return null;
        }

        var length = CodePointLength(trimmed)
            ?? throw new OperationDescriptionInvalidException("Описание содержит недопустимые символы.");
        if (length > MaxLength)
        {
            throw new OperationDescriptionInvalidException(
                $"Описание длиннее {MaxLength} символов ({length}). Сократите его — текст не обрезается автоматически.");
        }

        return trimmed;
    }

    /// <summary>
    /// <see cref="Normalize"/>, then <see cref="OperationDescriptionNotAllowedException"/> when a non-empty description is
    /// given for a kind that has none (a blank one is simply no description).
    /// </summary>
    public static string? NormalizeFor(OperationKind kind, string? value)
    {
        var normalized = Normalize(value);
        return normalized is not null && !IsAllowedFor(kind) ? throw new OperationDescriptionNotAllowedException() : normalized;
    }

    /// <summary>Only an income and an expense carry a description (transfers and corrections are out of scope, issue #130).</summary>
    public static bool IsAllowedFor(OperationKind kind) => kind is OperationKind.Income or OperationKind.Expense;

    /// <summary>The number of code points; null when the text has a lone surrogate.</summary>
    public static int? CodePointLength(string value)
    {
        var count = 0;
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            if (char.IsHighSurrogate(c))
            {
                if (i + 1 >= value.Length || !char.IsLowSurrogate(value[i + 1]))
                {
                    return null;
                }

                i++;
            }
            else if (char.IsLowSurrogate(c))
            {
                return null;
            }

            count++;
        }

        return count;
    }
}

/// <summary>
/// The description part of an edit (issue #130, PATCH semantics): <see cref="Keep"/> — the field was absent, the
/// description stays; <see cref="Set"/> — the field was given: a value replaces it, null or blank text clears it.
/// </summary>
public readonly record struct DescriptionChange(bool IsSet, string? Value)
{
    public static DescriptionChange Keep => default;

    public static DescriptionChange Set(string? value) => new(true, value);
}
