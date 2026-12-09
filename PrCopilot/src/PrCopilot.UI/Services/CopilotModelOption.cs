// Licensed under the MIT License.

namespace PrCopilot.UI.Services;

internal sealed record CopilotModelOption(string Id, string Name, string? MultiplierLabel = null)
{
    public string DisplayLabel => string.IsNullOrWhiteSpace(MultiplierLabel)
        ? (string.IsNullOrWhiteSpace(Name) ? Id : Name)
        : $"{(string.IsNullOrWhiteSpace(Name) ? Id : Name)} ({MultiplierLabel})";

    public override string ToString() => DisplayLabel;
}
