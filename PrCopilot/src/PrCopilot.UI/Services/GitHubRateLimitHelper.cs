// Licensed under the MIT License.

using System.Globalization;
using System.Text.RegularExpressions;

namespace PrCopilot.UI.Services;

internal static class GitHubRateLimitHelper
{
    private static readonly Regex ResetEpochRegex = new(
        @"reset(?:\s+at|\s*[:=])\s*(?<epoch>\d{10})",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static bool IsRateLimitError(Exception ex)
    {
        for (var current = ex; current != null; current = current.InnerException)
        {
            if (IsRateLimitMessage(current.Message))
                return true;
        }
        return false;
    }

    public static bool IsRateLimitMessage(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
            return false;

        return message.Contains("API rate limit exceeded", StringComparison.OrdinalIgnoreCase) ||
               message.Contains("secondary rate limit", StringComparison.OrdinalIgnoreCase) ||
               message.Contains("rate limit", StringComparison.OrdinalIgnoreCase) ||
               message.Contains("HTTP 429", StringComparison.OrdinalIgnoreCase) ||
               message.Contains("429 Too Many Requests", StringComparison.OrdinalIgnoreCase) ||
               message.Contains("abuse detection", StringComparison.OrdinalIgnoreCase);
    }

    public static bool TryParseResetTime(string? message, out DateTimeOffset resetAt)
    {
        resetAt = default;
        if (string.IsNullOrWhiteSpace(message))
            return false;

        var match = ResetEpochRegex.Match(message);
        if (match.Success &&
            long.TryParse(match.Groups["epoch"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var epoch))
        {
            resetAt = DateTimeOffset.FromUnixTimeSeconds(epoch);
            return true;
        }
        return false;
    }
}
