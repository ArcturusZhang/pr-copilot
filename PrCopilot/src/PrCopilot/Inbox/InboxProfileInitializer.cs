// Licensed under the MIT License.

using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace PrCopilot.Inbox;

internal static class InboxProfileInitializer
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly JsonSerializerOptions PrettyOptions = new(InboxJson.Options)
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static async Task<InboxProfileInitResult> InitializeAsync(
        string? host,
        IInboxGitHubClient? github = null,
        Func<InboxAccount, string>? profilePathResolver = null,
        CancellationToken cancellationToken = default)
    {
        var candidateHost = string.IsNullOrWhiteSpace(host) ? "github.com" : host.Trim();
        var validatedHost = InboxGitHubEndpoint.ValidateHost(candidateHost);

        var client = github ?? new InboxGitHubClient();
        InboxAccount account;
        try
        {
            account = await client.GetAccountAsync(validatedHost, cancellationToken).ConfigureAwait(false);
        }
        catch (InboxGitHubException ex)
        {
            throw new InboxGitHubException(
                $"Could not verify GitHub CLI authentication for '{validatedHost}': {ex.Message} " +
                $"Run 'gh auth login --hostname {validatedHost}' and try again.",
                ex.StatusCode);
        }

        var profileDirectory = (profilePathResolver ?? InboxPaths.Profile)(account);
        using (new InboxStore(profileDirectory, account))
        {
        }

        var optionsPath = Path.Combine(profileDirectory, "options.json");
        var createdOptions = false;
        if (!File.Exists(optionsPath))
        {
            var json = JsonSerializer.Serialize(new InboxOptions(), PrettyOptions).Replace("\r\n", "\n") + "\n";
            await File.WriteAllTextAsync(optionsPath, json, Utf8NoBom, cancellationToken).ConfigureAwait(false);
            createdOptions = true;
        }

        return new InboxProfileInitResult(account, profileDirectory, createdOptions);
    }
}
