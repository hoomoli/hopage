namespace Hopage.Api.Models;

public sealed record ServiceItemRequest(
    string Name,
    string Url,
    string? Group,
    string? Description,
    string? IconText,
    IReadOnlyList<string>? Tags,
    string? IconDataUrl = null);
