namespace Commute.Infrastructure;

/// <summary>
/// Remembers that an external service just failed, so that requests don't all wait for it to fail again.
/// </summary>
internal sealed class Cooldown(TimeProvider timeProvider, TimeSpan duration)
{
    private long _untilTicks;

    public bool IsActive => timeProvider.GetUtcNow().UtcTicks < Interlocked.Read(ref _untilTicks);

    public void Start() => Interlocked.Exchange(ref _untilTicks, (timeProvider.GetUtcNow() + duration).UtcTicks);
}
