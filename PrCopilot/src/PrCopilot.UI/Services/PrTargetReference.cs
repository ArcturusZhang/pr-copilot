// Licensed under the MIT License.

namespace PrCopilot.UI.Services;

internal sealed record PrTargetReference(string Owner, string Repo, int PrNumber)
{
    public string RepoFullName => $"{Owner}/{Repo}";
    public string DisplayKey => $"{Owner}/{Repo}#{PrNumber}";
}
