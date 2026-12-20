using System.Globalization;
using System.Text;

namespace LupexWallet.Debts.Application;

/// <summary>Opaque cursor over CreatedAt for the loan list.</summary>
public static class CreatedAtCursor
{
    public static string Encode(DateTimeOffset createdAt) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes(createdAt.ToString("O", CultureInfo.InvariantCulture)));

    public static DateTimeOffset? TryDecode(string? cursor)
    {
        if (string.IsNullOrWhiteSpace(cursor))
        {
            return null;
        }

        try
        {
            return DateTimeOffset.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(cursor)), CultureInfo.InvariantCulture);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    public static int ClampLimit(int limit) => Math.Clamp(limit <= 0 ? 20 : limit, 1, 100);
}
