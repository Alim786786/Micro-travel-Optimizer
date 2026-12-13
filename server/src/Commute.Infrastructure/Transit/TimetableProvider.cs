using Commute.Core.Planning;
using Commute.Core.Transit;
using Commute.Core.Transit.Live;

namespace Commute.Infrastructure.Transit;

/// <summary>
/// Holds the timetable in use. Read it once per request: a request that started before a new
/// feed was swapped in then finishes on the old one, which is freed when the last such request is done.
/// </summary>
public sealed class TimetableProvider
{
    private volatile LoadedTimetable? _current;

    /// <summary>Null until a feed has been imported and loaded.</summary>
    public RaptorRouter? Router => _current?.Router;

    /// <inheritdoc cref="Router"/>
    public LoadedTimetable? Current
    {
        get => _current;
        internal set => _current = value;
    }

    /// <summary>Changes the delays of a timetable, unless another one has been loaded since.</summary>
    /// <returns>The timetable with the new delays, or null if nothing was changed.</returns>
    internal LoadedTimetable? TrySetLive(LoadedTimetable loaded, LiveTimetable? live)
    {
        var updated = loaded with { Live = live };
        return ReferenceEquals(Interlocked.CompareExchange(ref _current, updated, loaded), loaded) ? updated : null;
    }
}
