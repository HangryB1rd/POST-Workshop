using System.Globalization;
using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Workshop.Api.Persistence;
using Workshop.Api.Scheduling;

namespace Workshop.Api.Features;

public static class ScheduleEndpoints
{
    public static DateTimeOffset Boundary(string? value)
    {
        Guard.Require(value is not null && Regex.IsMatch(value, @"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d{1,7})?(?:Z|[+-]\d{2}:\d{2})$", RegexOptions.IgnoreCase) && DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out _), "Дата должна быть ISO 8601 с Z или явным смещением.");
        return DateTimeOffset.Parse(value!, CultureInfo.InvariantCulture).ToUniversalTime();
    }
    public static void MapSchedule(this WebApplication app)
    {
        var api = app.MapGroup("/api").RequireAuthorization();
        api.MapGet("/schedule", async (string from, string to, WorkshopDb db, CalendarRules calendar, CancellationToken ct) => {
            var start = Boundary(from); var end = Boundary(to); Guard.Period(start, end);
            var posts = await db.Posts.AsNoTracking().OrderBy(p => p.Name).ToArrayAsync(ct);
            var hours = await db.WorkingHours.AsNoTracking().ToArrayAsync(ct);
            var reservations = await db.Reservations.AsNoTracking().Where(r => r.CancelledAt == null && r.StartsAt < end && r.EndsAt > start).ToArrayAsync(ct);
            var slotIds = reservations.Select(r => r.Id).ToArray();
            var works = await db.SessionWorks.AsNoTracking().Where(w => w.ReservationId != null && slotIds.Contains(w.ReservationId.Value)).ToArrayAsync(ct);
            var vehicleIds = reservations.Where(r => r.VehicleId != null).Select(r => r.VehicleId!.Value).Distinct().ToArray();
            var vehicles = await db.Vehicles.AsNoTracking().Where(v => vehicleIds.Contains(v.Id)).ToDictionaryAsync(v => v.Id, ct);
            var sessionIds = reservations.Where(r => r.SessionId != null).Select(r => r.SessionId!.Value).Distinct().ToArray();
            var sessions = await db.Sessions.AsNoTracking().Where(s => sessionIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, ct);
            return Results.Ok(new { from = start, to = end, timeZone = calendar.TimeZone, posts = posts.Select(p => {
                var windows = calendar.Windows(hours.Where(h => h.PostId == p.Id), start, end);
                var own = reservations.Where(r => r.PostId == p.Id).ToArray();
                var available = p.IsActive ? CalendarRules.Free(windows, own.Select(r => new TimeInterval(r.StartsAt, r.EndsAt)), 1) : [];
                return new { p.Id, p.Name, p.IsActive, workingIntervals = windows, freeIntervals = available,
                    slots = own.Where(r => r.Kind == "slot").Select(r => new { r.Id, r.SessionId, r.VehicleId, vehicle = vehicles[r.VehicleId!.Value], r.StartsAt, r.EndsAt, status = sessions[r.SessionId!.Value].Status, version = sessions[r.SessionId.Value].Version, works = works.Where(w => w.ReservationId == r.Id) }),
                    blocks = own.Where(r => r.Kind == "block").Select(r => new { r.Id, r.StartsAt, r.EndsAt, r.Reason }) };
            }) });
        });
        api.MapGet("/availability", async (string from, string to, [FromQuery] Guid[] workTypeIds, Guid? vehicleId, int? durationMinutes, WorkshopDb db, CalendarRules calendar, CancellationToken ct) => {
            var start = Boundary(from); var end = Boundary(to); Guard.Period(start, end);
            Guard.Require(workTypeIds.Length is > 0 and <= 100 && workTypeIds.Distinct().Count() == workTypeIds.Length, "Укажите уникальные workTypeIds.");
            var types = await db.WorkTypes.AsNoTracking().Where(w => workTypeIds.Contains(w.Id) && w.IsActive).ToArrayAsync(ct);
            Guard.Require(types.Length == workTypeIds.Length, "Вид работы не найден или отключён.");
            if (vehicleId is not null) Guard.Require(await db.Vehicles.AnyAsync(v => v.Id == vehicleId && v.IsActive, ct), "Автомобиль не найден или отключён.", 404);
            var duration = durationMinutes ?? types.Sum(w => w.DefaultDurationMinutes);
            Guard.Require(duration is > 0 and <= 1440, "Длительность должна быть 1..1440 минут.");
            var posts = await db.Posts.AsNoTracking().Where(p => p.IsActive && db.PostWorkTypes.Count(w => w.PostId == p.Id && workTypeIds.Contains(w.WorkTypeId)) == workTypeIds.Length).OrderBy(p => p.Name).ToArrayAsync(ct);
            var hours = await db.WorkingHours.AsNoTracking().ToArrayAsync(ct);
            var busy = await db.Reservations.AsNoTracking().Where(r => r.CancelledAt == null && r.StartsAt < end && r.EndsAt > start).ToArrayAsync(ct);
            return Results.Ok(new { from = start, to = end, durationMinutes = duration, timeZone = calendar.TimeZone,
                posts = posts.Select(p => new { p.Id, p.Name, intervals = CalendarRules.Free(calendar.Windows(hours.Where(h => h.PostId == p.Id), start, end), busy.Where(r => r.PostId == p.Id || (vehicleId != null && r.VehicleId == vehicleId)).Select(r => new TimeInterval(r.StartsAt, r.EndsAt)), duration) }) });
        });
        api.MapGet("/maintenance/{id:guid}", async (Guid id, WorkshopDb db, CancellationToken ct) => {
            var session = await db.Sessions.AsNoTracking().Include(s => s.Works).SingleOrDefaultAsync(s => s.Id == id, ct) ?? throw new DomainError("Обслуживание не найдено.", 404);
            var slots = await db.Reservations.AsNoTracking().Where(r => r.SessionId == id).OrderBy(r => r.StartsAt).ToArrayAsync(ct);
            return Results.Ok(new { session, slots });
        });
        api.MapPost("/maintenance", async (CreateMaintenance input, PlanningService service, ClaimsPrincipal user, CancellationToken ct) => {
            var session = await service.Create(input, user.Actor(), ct); return Results.Created($"/api/maintenance/{session.Id}", session);
        });
        api.MapPost("/maintenance/{id:guid}/plan", async (Guid id, PlanMaintenance input, PlanningService service, ClaimsPrincipal user, CancellationToken ct) => Results.Ok(await service.Plan(id, input, user.Actor(), ct)));
        api.MapPut("/maintenance/{id:guid}/schedule", async (Guid id, MoveMaintenance input, PlanningService service, CancellationToken ct) => Results.Ok(await service.Move(id, input, ct)));
        api.MapPost("/maintenance/{id:guid}/cancel", async (Guid id, VersionInput input, PlanningService service, CancellationToken ct) => Results.Ok(await service.Cancel(id, input.Version, ct)));
        api.MapPost("/post-blocks", async (BlockInput input, PlanningService service, ClaimsPrincipal user, CancellationToken ct) => Results.Created("/api/schedule", await service.Block(input, user.Actor(), ct))).RequireAuthorization("admin");
        api.MapPut("/post-blocks/{id:guid}", async (Guid id, MoveBlockInput input, PlanningService service, CancellationToken ct) => Results.Ok(await service.MoveBlock(id, input, ct))).RequireAuthorization("admin");
        api.MapDelete("/post-blocks/{id:guid}", async (Guid id, PlanningService service, CancellationToken ct) => { await service.CancelBlock(id, ct); return Results.NoContent(); }).RequireAuthorization("admin");
    }
}
