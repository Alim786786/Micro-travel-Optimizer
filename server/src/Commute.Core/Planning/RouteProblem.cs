using Commute.Core.Contracts;

namespace Commute.Core.Planning;

/// <summary>
/// What the optimizer has to solve. Places are indexes into the list of points that the travel times were prepared
/// for, and times are minutes of a <see cref="PlanClock"/>.
/// </summary>
/// <param name="StartStop">The stop where the day starts, when there is no separate origin.</param>
internal sealed record RouteProblem(
    IReadOnlyList<ProblemStop> Stops, int StartPoint, int StartMinute, int? StartStop, int? Deadline, DriveWith DriveWith);

/// <param name="Open">Service can't start earlier; arriving before it means waiting.</param>
/// <param name="Close">Arriving after it is late.</param>
/// <param name="By">The only mode to use for getting to this stop.</param>
internal sealed record ProblemStop(
    int Point, int ServiceMinutes = 0, int Priority = 1, bool IsFinal = false, TravelMode? By = null, int Open = 0, int Close = int.MaxValue);

/// <summary>The modes a schedule may use, unless a stop has its own.</summary>
internal readonly record struct ModeSet(bool Transit, bool Walk, bool Drive)
{
    public bool IsEmpty => !Transit && !Walk && !Drive;
}
