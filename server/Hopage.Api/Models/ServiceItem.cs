namespace Hopage.Api.Models;

public sealed record ServiceItem(
    string Id,
    string Name,
    string Url,
    string Group,
    string Description,
    string IconText,
    string Status,
    IReadOnlyList<string> Tags,
    string? IconDataUrl = null);
