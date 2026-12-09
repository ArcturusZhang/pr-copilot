// Licensed under the MIT License.

namespace PrCopilot.UI.ViewModels;

internal sealed record RepoFilterOption(string? Repository, int Count)
{
    public string DisplayLabel => Repository == null
        ? $"All repositories ({Count})"
        : $"{Repository} ({Count})";

    public override string ToString() => DisplayLabel;
}
