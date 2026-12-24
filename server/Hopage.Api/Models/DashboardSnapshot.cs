namespace Hopage.Api.Models;

public sealed record DashboardSnapshot(
    string Source,
    DashboardSettings Settings,
    IReadOnlyList<string> GroupOrder,
    IReadOnlyList<ServiceItem> Services);
