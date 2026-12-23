namespace LupexWallet.Debts.Domain;

/// <summary>
/// Text rules of a loan (issue #140, ADR-0026 §11). The loan name keeps the rule it had while the creditor dictionary existed
/// (required, trimmed); the creditor name is required, trimmed and at most <see cref="MaxCreditorNameLength"/> characters.
/// </summary>
public static class LoanNames
{
    public const int MaxCreditorNameLength = 200;

    public static string RequireName(string? name) =>
        string.IsNullOrWhiteSpace(name) ? throw new DebtsNameRequiredException() : name.Trim();

    public static string RequireCreditorName(string? creditorName)
    {
        var trimmed = creditorName?.Trim();
        return string.IsNullOrEmpty(trimmed) || trimmed.Length > MaxCreditorNameLength
            ? throw new LoanCreditorNameInvalidException()
            : trimmed;
    }
}
