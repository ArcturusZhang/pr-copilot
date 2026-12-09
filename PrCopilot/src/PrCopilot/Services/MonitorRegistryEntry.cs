// Licensed under the MIT License.

namespace PrCopilot.Services;

internal sealed record MonitorRegistryEntry
{
    public int SchemaVersion { get; init; } = 1;
    public required string Key { get; init; }
    public int PrNumber { get; init; }
    public string? Owner { get; init; }
    public string? Repo { get; init; }
    public string? PrTitle { get; init; }
    public string? PrUrl { get; init; }
    public required string LogFile { get; init; }
    public required string TriggerFile { get; init; }
    public string? DebugFile { get; init; }
    public int ServerPid { get; init; }
    public DateTimeOffset StartedAt { get; init; }
}
