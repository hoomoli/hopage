namespace Hopage.Api.Models;

public sealed record DashboardLayout(
    IReadOnlyList<string> ServiceIds,
    IReadOnlyList<string> GroupOrder);
