// Licensed under the MIT License.

using System.Text.RegularExpressions;

namespace PrCopilot.Inbox;

internal sealed record InboxOptions
{
    internal const string DefaultReviewFooter = "🤖 arcturus-copilot";

    public int TriageConcurrency { get; init; } = 8;
    public int PollIntervalSeconds { get; init; } = 60;
    public int LaunchAcknowledgmentSeconds { get; init; } = 120;
    public int ClosedMentionWindowDays { get; init; } = 30;
    public List<string> WorkerCommand { get; init; } = ["copilot"];
    public string? ReviewFooter { get; init; } = DefaultReviewFooter;
    public string? ReviewSkill { get; init; }
    public string? RepoSkill { get; init; }
    public InboxAutoReviewOptions AutoReview { get; init; } = new();

    public TimeSpan? ClosedMentionWindow => ClosedMentionWindowDays > 0 ? TimeSpan.FromDays(ClosedMentionWindowDays) : null;
    public string? EffectiveReviewFooter => string.IsNullOrWhiteSpace(ReviewFooter) ? null : ReviewFooter.Trim();
    public string? EffectiveReviewSkill => string.IsNullOrWhiteSpace(ReviewSkill) ? null : ReviewSkill.Trim();
    public string? EffectiveRepoSkill => string.IsNullOrWhiteSpace(RepoSkill) ? null : RepoSkill.Trim();

    public void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(TriageConcurrency, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(PollIntervalSeconds, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(LaunchAcknowledgmentSeconds, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(ClosedMentionWindowDays);
        if (WorkerCommand is not { Count: > 0 } || WorkerCommand.Any(string.IsNullOrWhiteSpace) ||
            WorkerCommand.Any(argument => argument.Contains(';') || argument.Any(char.IsControl)))
            throw new ArgumentException("workerCommand must be a nonempty command plus arguments without semicolons or control characters.");
        if (ReviewFooter is not null && ReviewFooter.Any(char.IsControl))
            throw new ArgumentException("reviewFooter cannot contain control characters or line breaks.");
        ValidateSkillName(ReviewSkill, "reviewSkill");
        ValidateSkillName(RepoSkill, "repoSkill");
        if (AutoReview is null)
            throw new ArgumentException("autoReview must be an object when present.");
        AutoReview.Validate();
    }

    private static void ValidateSkillName(string? value, string name)
    {
        if (string.IsNullOrWhiteSpace(value))
            return;
        if (!Regex.IsMatch(value.Trim(), @"\A[A-Za-z0-9][A-Za-z0-9._-]*\z"))
            throw new ArgumentException($"{name} must be a skill identifier (letters, digits, '.', '_', or '-').");
    }
}
