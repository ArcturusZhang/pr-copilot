// Licensed under the MIT License.

namespace PrCopilot.UI.Services;

internal sealed class PrRateLimitCoordinator : IDisposable
{
    private readonly object _gate = new();
    private readonly SemaphoreSlim _concurrencyGate;
    private DateTimeOffset? _rateLimitedUntil;
    private int _consecutiveRateLimits;
    private bool _disposed;

    public PrRateLimitCoordinator(int maxConcurrentFetches = 2)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxConcurrentFetches, 1);
        _concurrencyGate = new SemaphoreSlim(maxConcurrentFetches, maxConcurrentFetches);
    }

    public event Action? StateChanged;

    public SemaphoreSlim ConcurrencyGate => _concurrencyGate;

    public DateTimeOffset? RateLimitedUntil
    {
        get
        {
            lock (_gate)
                return _rateLimitedUntil;
        }
    }

    public bool IsRateLimited(DateTimeOffset now)
    {
        lock (_gate)
        {
            if (_rateLimitedUntil == null)
                return false;
            if (now >= _rateLimitedUntil.Value)
            {
                _rateLimitedUntil = null;
                return false;
            }
            return true;
        }
    }

    public DateTimeOffset RecordRateLimit(DateTimeOffset? serverResetAt, DateTimeOffset now)
    {
        DateTimeOffset until;
        lock (_gate)
        {
            _consecutiveRateLimits++;
            var fallbackMinutes = Math.Min(15, 5 * _consecutiveRateLimits);
            var candidate = serverResetAt is { } reset && reset > now
                ? reset.AddSeconds(5)
                : now.AddMinutes(fallbackMinutes);

            until = _rateLimitedUntil is { } existing && existing > candidate ? existing : candidate;
            _rateLimitedUntil = until;
        }

        StateChanged?.Invoke();
        return until;
    }

    public void RecordSuccess()
    {
        var changed = false;
        lock (_gate)
        {
            if (_consecutiveRateLimits != 0 || _rateLimitedUntil != null)
            {
                _consecutiveRateLimits = 0;
                _rateLimitedUntil = null;
                changed = true;
            }
        }

        if (changed)
            StateChanged?.Invoke();
    }

    public string? FormatBanner(DateTimeOffset now)
    {
        var until = RateLimitedUntil;
        if (until == null || now >= until.Value)
            return null;
        var remaining = until.Value - now;
        var minutes = Math.Max(1, (int)Math.Ceiling(remaining.TotalMinutes));
        return $"GitHub API rate limit exceeded. Automatic PR polling is paused until {until.Value.LocalDateTime:h:mm:ss tt} (~{minutes} min).";
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _concurrencyGate.Dispose();
    }
}
