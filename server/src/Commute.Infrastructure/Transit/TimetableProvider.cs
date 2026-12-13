using Commute.Core.Planning;
using Commute.Core.Transit;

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
}
