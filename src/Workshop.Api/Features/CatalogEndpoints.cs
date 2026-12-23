using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Workshop.Api.Domain;
using Workshop.Api.Persistence;
using Workshop.Api.Scheduling;

namespace Workshop.Api.Features;

public static class CatalogEndpoints
{
    public sealed record VehicleInput(string Brand, string Model, string? Vin, string? PlateNumber, int? Year);
    public sealed record WorkTypeInput(string Name, string? Description, int DefaultDurationMinutes);
    public sealed record PostInput(string Name, string? Description);
    public sealed record HourInput(int DayOfWeek, TimeOnly StartTime, TimeOnly EndTime);
    public sealed record SettingsInput(Guid[] WorkTypeIds, HourInput[] WorkingHours, bool IsActive);
    public sealed record UserInput(string FullName, string Email, string Password, string Role);
    public sealed record UserSettings(string Role, bool IsActive);

    public static void MapCatalog(this WebApplication app)
    {
        var api = app.MapGroup("/api").RequireAuthorization();
        api.MapGet("/catalog", async (WorkshopDb db, CalendarRules calendar, CancellationToken ct) => Results.Ok(new {
            timeZone = calendar.TimeZone,
            vehicles = await db.Vehicles.AsNoTracking().OrderBy(x => x.Brand).Take(1000).ToArrayAsync(ct),
            posts = await db.Posts.AsNoTracking().OrderBy(x => x.Name).ToArrayAsync(ct),
            workTypes = await db.WorkTypes.AsNoTracking().OrderBy(x => x.Name).ToArrayAsync(ct),
            capabilities = await db.PostWorkTypes.AsNoTracking().ToArrayAsync(ct),
            workingHours = await db.WorkingHours.AsNoTracking().ToArrayAsync(ct)
        }));
        api.MapPost("/vehicles", async (VehicleInput input, WorkshopDb db, CancellationToken ct) => {
            var vin = Normalize(input.Vin); var plate = Normalize(input.PlateNumber);
            Guard.Require(vin is null || System.Text.RegularExpressions.Regex.IsMatch(vin, "^[A-HJ-NPR-Z0-9]{17}$"), "VIN должен содержать 17 допустимых символов.");
            Guard.Require(plate is null || plate.Length <= 32, "Номер слишком длинный.");
            Guard.Require(input.Year is null or >= 1886 and <= 2200, "Некорректный год.");
            var entity = new Vehicle { Brand = Guard.Text(input.Brand, 100, "brand"), Model = Guard.Text(input.Model, 100, "model"), Vin = vin, PlateNumber = plate, Year = input.Year };
            db.Vehicles.Add(entity); await db.SaveChangesAsync(ct); return Results.Created($"/api/vehicles/{entity.Id}", entity);
        });
        api.MapGet("/vehicles/{id:guid}", async (Guid id, WorkshopDb db, CancellationToken ct) =>
            await db.Vehicles.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct) is { } v ? Results.Ok(v) : Results.NotFound());
        api.MapPost("/work-types", async (WorkTypeInput input, WorkshopDb db, CancellationToken ct) => {
            Guard.Require(input.DefaultDurationMinutes is > 0 and <= 1440, "Норматив должен быть 1..1440 минут.");
            Guard.Require(input.Description is null || input.Description.Length <= 2000, "Описание слишком длинное.");
            var entity = new WorkType { Name = Guard.Text(input.Name, 200, "name"), Description = input.Description, DefaultDurationMinutes = input.DefaultDurationMinutes };
            db.WorkTypes.Add(entity); await db.SaveChangesAsync(ct); return Results.Created("/api/catalog", entity);
        }).RequireAuthorization("admin");
        api.MapPost("/posts", async (PostInput input, WorkshopDb db, CancellationToken ct) => {
            Guard.Require(input.Description is null || input.Description.Length <= 2000, "Описание слишком длинное.");
            var entity = new ServicePost { Name = Guard.Text(input.Name, 100, "name"), Description = input.Description };
            db.Posts.Add(entity); await db.SaveChangesAsync(ct); return Results.Created("/api/catalog", entity);
        }).RequireAuthorization("admin");
        api.MapPut("/posts/{id:guid}/settings", async (Guid id, SettingsInput input, WorkshopDb db, TimeProvider clock, CancellationToken ct) => {
            Guard.Require(input.WorkTypeIds is { Length: <= 1000 } && input.WorkingHours is { Length: <= 100 } && input.WorkingHours.All(h => h is not null), "Некорректные возможности или график.");
            Guard.Require(input.WorkTypeIds!.Distinct().Count() == input.WorkTypeIds.Length, "Повторяющиеся виды работ.");
            foreach (var h in input.WorkingHours!) Guard.Require(h.DayOfWeek is >= 1 and <= 7 && h.StartTime < h.EndTime, "Некорректный рабочий интервал.");
            var hours = input.WorkingHours!;
            for (var i = 0; i < hours.Length; i++)
            for (var j = i + 1; j < hours.Length; j++)
                Guard.Require(hours[i].DayOfWeek != hours[j].DayOfWeek || hours[i].StartTime >= hours[j].EndTime || hours[j].StartTime >= hours[i].EndTime, "Рабочие интервалы пересекаются.");
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await db.LockPlanning(ct);
            var post = await db.Posts.SingleOrDefaultAsync(p => p.Id == id, ct) ?? throw new DomainError("Пост не найден.", 404);
            Guard.Require(!await db.Reservations.AnyAsync(r => r.PostId == id && r.CancelledAt == null && r.EndsAt > clock.GetUtcNow(), ct), "Перед изменением графика/возможностей перенесите или отмените будущие резервирования.", 409);
            Guard.Require(await db.WorkTypes.CountAsync(w => input.WorkTypeIds.Contains(w.Id) && w.IsActive, ct) == input.WorkTypeIds.Length, "Активные виды работ не найдены.");
            await db.PostWorkTypes.Where(p => p.PostId == id).ExecuteDeleteAsync(ct);
            await db.WorkingHours.Where(p => p.PostId == id).ExecuteDeleteAsync(ct);
            db.PostWorkTypes.AddRange(input.WorkTypeIds.Select(w => new PostWorkType { PostId = id, WorkTypeId = w }));
            db.WorkingHours.AddRange(hours.Select(h => new WorkingHours { PostId = id, DayOfWeek = h.DayOfWeek, StartTime = h.StartTime, EndTime = h.EndTime }));
            post.IsActive = input.IsActive;
            await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return Results.NoContent();
        }).RequireAuthorization("admin");
        api.MapGet("/users", async (WorkshopDb db, CancellationToken ct) => Results.Ok(await db.Users.AsNoTracking().Select(u => new { u.Id, u.FullName, u.Email, u.Role, u.IsActive }).ToArrayAsync(ct))).RequireAuthorization("admin");
        api.MapPost("/users", async (UserInput input, WorkshopDb db, IPasswordHasher<User> hasher, CancellationToken ct) => {
            Guard.Require(input.Role is "manager" or "admin", "Неизвестная роль.");
            Guard.Require(input.Password is { Length: >= 12 and <= 256 }, "Пароль должен содержать 12..256 символов.");
            var email = Guard.Text(input.Email, 254, "email").ToLowerInvariant();
            Guard.Require(System.Net.Mail.MailAddress.TryCreate(email, out var parsed) && parsed.Address == email, "Некорректный email.");
            var user = new User { FullName = Guard.Text(input.FullName, 200, "fullName"), Email = email, Role = input.Role };
            user.PasswordHash = hasher.HashPassword(user, input.Password);
            db.Users.Add(user); await db.SaveChangesAsync(ct); return Results.Created("/api/users", new { user.Id, user.FullName, user.Email, user.Role });
        }).RequireAuthorization("admin");
        api.MapPut("/users/{id:guid}", async (Guid id, UserSettings input, WorkshopDb db, CancellationToken ct) => {
            Guard.Require(input.Role is "manager" or "admin", "Неизвестная роль.");
            await using var tx = await db.Database.BeginTransactionAsync(ct); await db.LockPlanning(ct);
            var user = await db.Users.SingleOrDefaultAsync(u => u.Id == id, ct) ?? throw new DomainError("Пользователь не найден.", 404);
            if (user.IsActive && user.Role == "admin" && (!input.IsActive || input.Role != "admin"))
                Guard.Require(await db.Users.CountAsync(u => u.IsActive && u.Role == "admin", ct) > 1, "Нельзя отключить последнего администратора.", 409);
            user.Role = input.Role; user.IsActive = input.IsActive;
            await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return Results.NoContent();
        }).RequireAuthorization("admin");
    }
    private static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim().ToUpperInvariant();
}
