using MementoMori.Ortega.Share;
using MementoMori.Ortega.Share.Master.Data;
using MementoMori.Ortega.Share.Utils;
using MementoMori.Ortega.Share.Enums;

namespace MementoMori.Api.Utils;

/// <summary>
/// Time manager - an independent instance per account, handling time zone differences.
///
/// Keeps the legacy API externally (DiffFromUtc / ServerNow / IsInTime / SetTimeServerMb),
/// while the internal implementation is delegated to OrtegaTimeManager for a smooth replacement.
/// </summary>
public class TimeManager
{
    private OrtegaTimeManager _inner = new();

    public TimeSpan DiffFromUtc => TimeSpan.FromMilliseconds(_inner.DifferenceFromUtc);

    internal bool HasServerClock { get; private set; }

    public DateTime ServerNow => _inner.GetLocalDateTime();

    /// <summary>The current server day starts at 04:00, with both timestamps on the server wall clock.</summary>
    internal long ServerDayStart => _inner.GetLocalTodayChangeDayTimeStamp();

    internal bool IsEarlierServerDay(long serverStampMs) => serverStampMs < ServerDayStart;

    /// <summary>Converts a server stamp (see <see cref="ServerStampToUtcMs(long, TimeSpan)"/>) to real UTC epoch ms.</summary>
    public long ServerStampToUtcMs(long serverStampMs) => ServerStampToUtcMs(serverStampMs, DiffFromUtc);

    /// <summary>
    /// Many server times are the server's wall clock written as epoch ms, not real UTC: the cave's UtcEndTimeStamp
    /// (term 37 said 04:00 "UTC" and really ended at 04:00 UTC-7, the daily reset) and Level Link's UnavailableTime
    /// (a slot emptied at 20:53 UTC said 13:53 the next day: the 24 h cooldown on the UTC-7 clock).
    /// </summary>
    public static long ServerStampToUtcMs(long serverStampMs, TimeSpan diffFromUtc) =>
        serverStampMs - (long)diffFromUtc.TotalMilliseconds;

    public void SetTimeServerMb(TimeServerMB timeServerMb)
    {
        if (timeServerMb == null)
        {
            throw new ArgumentNullException(nameof(timeServerMb));
        }

        _inner = new OrtegaTimeManager(timeServerMb);
        HasServerClock = true;
    }

    public bool IsInTime(IHasStartEndTime hasStartEndTime)
    {
        if (hasStartEndTime == null)
        {
            throw new ArgumentNullException(nameof(hasStartEndTime));
        }

        return _inner.IsInTime(hasStartEndTime);
    }

    public bool IsInTime(IHasStartEndTimeZone hasStartEndTimeZone)
    {
        if (hasStartEndTimeZone == null)
        {
            throw new ArgumentNullException(nameof(hasStartEndTimeZone));
        }

        return _inner.IsInTime(hasStartEndTimeZone);
    }
}
