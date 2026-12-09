// Licensed under the MIT License.

using System.Globalization;
using System.Text.RegularExpressions;

namespace PrCopilot.UI.Services;

internal static class PrTargetParser
{
    private static readonly Regex UrlRegex = new(
        @"^https?://[^/\s]+/(?<owner>[A-Za-z0-9_.-]+)/(?<repo>[A-Za-z0-9_.-]+)/pull/(?<num>\d+)(?:/.*)?$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex OwnerRepoNumberRegex = new(
        @"^(?<owner>[A-Za-z0-9_.-]+)/(?<repo>[A-Za-z0-9_.-]+)(?:#|\s+)(?<num>\d+)$",
        RegexOptions.Compiled);

    private static readonly Regex BareNumberRegex = new(
        @"^#?(?<num>\d+)$",
        RegexOptions.Compiled);

    public static bool TryParseExplicit(string? input, out PrTargetReference? target)
    {
        target = null;
        var text = (input ?? "").Trim();
        if (string.IsNullOrEmpty(text))
            return false;

        var urlMatch = UrlRegex.Match(text);
        if (urlMatch.Success &&
            int.TryParse(urlMatch.Groups["num"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var urlNum) &&
            urlNum > 0)
        {
            target = new PrTargetReference(urlMatch.Groups["owner"].Value, urlMatch.Groups["repo"].Value, urlNum);
            return true;
        }

        var slugMatch = OwnerRepoNumberRegex.Match(text);
        if (slugMatch.Success &&
            int.TryParse(slugMatch.Groups["num"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var slugNum) &&
            slugNum > 0)
        {
            target = new PrTargetReference(slugMatch.Groups["owner"].Value, slugMatch.Groups["repo"].Value, slugNum);
            return true;
        }

        return false;
    }

    public static bool TryParseBareNumber(string? input, out int prNumber)
    {
        prNumber = 0;
        var text = (input ?? "").Trim();
        var match = BareNumberRegex.Match(text);
        return match.Success &&
               int.TryParse(match.Groups["num"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out prNumber) &&
               prNumber > 0;
    }
}
