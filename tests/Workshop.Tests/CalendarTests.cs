using Workshop.Api.Domain;
using Workshop.Api.Scheduling;
using Xunit;

namespace Workshop.Tests;

public class CalendarTests
{
    private static DateTimeOffset At(int hour, int minute = 0) => new(2030, 1, 7, hour, minute, 0, TimeSpan.Zero);
    [Fact]
    public void Adjacent_intervals_do_not_overlap() =>
        Assert.False(CalendarRules.Overlaps(new(At(9), At(10)), new(At(10), At(11))));

    [Fact]
    public void Free_time_merges_overlapping_occupancy_and_clips_boundaries()
    {
        var free = CalendarRules.Free([new(At(8), At(18))], [new(At(7), At(9)), new(At(10), At(12)), new(At(11), At(13)), new(At(16), At(19))], 60);
        Assert.Equal([new TimeInterval(At(9), At(10)), new TimeInterval(At(13), At(16))], free);
    }
    [Fact]
    public void Service_cannot_cross_lunch_break()
    {
        var calendar = new CalendarRules(TimeZoneInfo.Utc);
        var hours = new[] { new WorkingHours { DayOfWeek = 1, StartTime = new(8, 0), EndTime = new(12, 0) }, new WorkingHours { DayOfWeek = 1, StartTime = new(13, 0), EndTime = new(18, 0) } };
        Assert.False(calendar.Fits(hours, At(11), At(14)));
        Assert.True(calendar.Fits(hours, At(13), At(14)));
    }
    [Fact]
    public void Local_schedule_is_converted_to_utc()
    {
        var calendar = new CalendarRules(TimeZoneInfo.FindSystemTimeZoneById("Europe/Moscow"));
        var hours = new[] { new WorkingHours { DayOfWeek = 1, StartTime = new(8, 0), EndTime = new(18, 0) } };
        Assert.True(calendar.Fits(hours, At(5), At(6)));
        Assert.False(calendar.Fits(hours, At(4), At(6)));
    }
    [Fact]
    public void Missing_timezone_is_rejected() =>
        Assert.Throws<DomainError>(() => Workshop.Api.Features.ScheduleEndpoints.Boundary("2030-01-07T10:00:00"));
    [Fact]
    public void Ambiguous_dst_boundary_is_rejected()
    {
        var calendar = new CalendarRules(TimeZoneInfo.FindSystemTimeZoneById("America/New_York"));
        var hours = new[] { new WorkingHours { DayOfWeek = 7, StartTime = new(1, 30), EndTime = new(3, 0) } };
        Assert.Throws<DomainError>(() => calendar.Windows(hours, new(2030, 11, 3, 0, 0, 0, TimeSpan.Zero), new(2030, 11, 4, 0, 0, 0, TimeSpan.Zero)));
    }
}
