using System.Text.RegularExpressions;

namespace Barbershop.Services;

/// <summary>Input checks. Each Check method returns an error message, or null when the value is valid.</summary>
public static class Validation
{
    private static readonly Regex UsernamePattern = new(@"^[A-Za-z0-9._]{4,20}$");
    private static readonly Regex NamePattern = new(@"^[\p{L}][\p{L} .'\-]{1,59}$");
    private static readonly Regex EmailPattern = new(@"^[^@\s]+@[^@\s]+\.[A-Za-z]{2,}$");
    private static readonly Regex ReferencePattern = new(@"^[A-Za-z0-9\-]{6,30}$");

    public static string? CheckName(string value) =>
        NamePattern.IsMatch(value.Trim()) ? null : "Name must be 2-60 letters (spaces, periods, apostrophes and hyphens allowed).";

    public static string? CheckUsername(string value) =>
        UsernamePattern.IsMatch(value) ? null : "Username must be 4-20 characters: letters, numbers, periods or underscores.";

    public static string? CheckEmail(string value) =>
        EmailPattern.IsMatch(value.Trim()) ? null : "Enter a valid email address (e.g. name@example.com).";

    public static string? CheckPassword(string value, int minLength)
    {
        if (value.Length < minLength) return $"Password must be at least {minLength} characters.";
        if (value.Length > 64) return "Password must be at most 64 characters.";
        if (value.Any(char.IsWhiteSpace)) return "Password must not contain spaces.";
        if (!value.Any(char.IsLetter) || !value.Any(char.IsDigit)) return "Password must contain at least one letter and one number.";
        return null;
    }

    public static string? CheckReference(string value) =>
        ReferencePattern.IsMatch(value) ? null : "Reference number must be 6-30 letters, digits or hyphens.";

    public static string? CheckText(string value, int maxLength, string field = "Value")
    {
        if (string.IsNullOrWhiteSpace(value)) return $"{field} is required.";
        return value.Trim().Length > maxLength ? $"{field} must be at most {maxLength} characters." : null;
    }

    /// <summary>Throws a BusinessRuleException when an error message is present.</summary>
    public static void Ensure(string? error)
    {
        if (error != null) throw new BusinessRuleException(error);
    }
}
