using Workshop.Api.Domain;

namespace Workshop.Api.Scheduling;

public sealed class CalendarRules(TimeZoneInfo zone)
{
    public string TimeZone => zone.Id;
    public static bool Overlaps(TimeInterval a, TimeInterval b) => a.StartsAt < b.EndsAt && b.StartsAt < a.EndsAt;

    public IReadOnlyList<TimeInterval> Windows(IEnumerable<WorkingHours> hours, DateTimeOffset from, DateTimeOffset to)
    {
        var result = new List<TimeInterval>();
        var first = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(from, zone).DateTime);
        var last = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(to, zone).DateTime);
        for (var date = first; date <= last; date = date.AddDays(1))
        {
            var day = date.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)date.DayOfWeek;
            foreach (var h in hours.Where(h => h.DayOfWeek == day))
            {
                var start = ToUtc(date, h.StartTime); var end = ToUtc(date, h.EndTime);
                if (start < to && from < end) result.Add(new(start > from ? start : from, end < to ? end : to));
            }
        }
        return result.OrderBy(x => x.StartsAt).ToArray();
    }
    public bool Fits(IEnumerable<WorkingHours> hours, DateTimeOffset start, DateTimeOffset end) =>
        Windows(hours, start, end).Any(w => w.StartsAt <= start && w.EndsAt >= end);

    private DateTimeOffset ToUtc(DateOnly date, TimeOnly time)
    {
        var local = date.ToDateTime(time, DateTimeKind.Unspecified);
        Guard.Require(!zone.IsInvalidTime(local) && !zone.IsAmbiguousTime(local), "Граница графика попала в неоднозначное/несуществующее местное время.");
        return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(local, zone));
    }
    public static IReadOnlyList<TimeInterval> Free(IEnumerable<TimeInterval> windows, IEnumerable<TimeInterval> busy, int durationMinutes)
    {
        var result = new List<TimeInterval>();
        var sorted = busy.OrderBy(x => x.StartsAt).ToArray();
        foreach (var w in windows)
        {
            var cursor = w.StartsAt;
            foreach (var b in sorted.Where(b => Overlaps(w, b)))
            {
                if (b.StartsAt > cursor) Add(cursor, b.StartsAt);
                if (b.EndsAt > cursor) cursor = b.EndsAt;
                if (cursor >= w.EndsAt) break;
            }
            if (cursor < w.EndsAt) Add(cursor, w.EndsAt);
        }
        return result;
        void Add(DateTimeOffset start, DateTimeOffset end)
        { if ((end - start).TotalMinutes >= durationMinutes) result.Add(new(start, end)); }
    }
}
