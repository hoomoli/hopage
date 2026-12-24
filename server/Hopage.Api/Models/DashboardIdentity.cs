namespace Hopage.Api.Models;

public sealed record DashboardIdentity(string Issuer, string Subject)
{
    private const int MaxIdentityCharacters = 1024;

    public string Issuer { get; } = Required(Issuer, nameof(Issuer));
    public string Subject { get; } = Required(Subject, nameof(Subject));

    private static string Required(string value, string name)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException($"{name} is required.", name);
        }

        var normalized = value.Trim();
        return normalized.Length <= MaxIdentityCharacters
            ? normalized
            : throw new ArgumentException(
                $"{name} exceeds the {MaxIdentityCharacters}-character limit.",
                name);
    }
}
