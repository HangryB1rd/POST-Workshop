using Microsoft.EntityFrameworkCore;
using Workshop.Api.Domain;
using Workshop.Api.Persistence;

namespace Workshop.Api.Scheduling;

public sealed class PlanningService(WorkshopDb db, CalendarRules calendar, TimeProvider clock)
{
    public async Task<MaintenanceSession> Create(CreateMaintenance input, Guid actor, CancellationToken ct)
    {
        Guard.Require(input.Works is { Length: > 0 and <= 100 } && input.Slots is not null, "Укажите 1..100 работ и массив slots.");
        Guard.Require(input.Comment is null || input.Comment.Length <= 2000, "Комментарий слишком длинный.");
        var works = input.Works!;
        Guard.Require(works.All(w => w is not null) && works.Select(w => w.WorkTypeId).Distinct().Count() == works.Length, "Работы не должны повторяться.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockPlanning(ct);
        Guard.Require(await db.Vehicles.AnyAsync(x => x.Id == input.VehicleId && x.IsActive, ct), "Активный автомобиль не найден.", 404);
        var ids = works.Select(x => x.WorkTypeId).ToArray();
        var types = await db.WorkTypes.Where(x => ids.Contains(x.Id) && x.IsActive).ToDictionaryAsync(x => x.Id, ct);
        Guard.Require(types.Count == ids.Length, "Один или несколько видов работ отсутствуют или отключены.");
        var session = new MaintenanceSession { VehicleId = input.VehicleId, Comment = input.Comment, CreatedBy = actor,
            CreatedAt = clock.GetUtcNow(), UpdatedAt = clock.GetUtcNow() };
        foreach (var w in works)
        {
            var duration = w.DurationMinutes ?? types[w.WorkTypeId].DefaultDurationMinutes;
            Guard.Require(duration is > 0 and <= 1440, "Длительность работы должна быть 1..1440 минут.");
            session.Works.Add(new() { SessionId = session.Id, WorkTypeId = w.WorkTypeId, NameSnapshot = types[w.WorkTypeId].Name, PlannedDurationMinutes = duration });
        }
        db.Sessions.Add(session);
        await db.SaveChangesAsync(ct);
        if (input.Slots!.Length > 0) await Assign(session, input.Slots, actor, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return session;
    }

    public async Task<MaintenanceSession> Plan(Guid id, PlanMaintenance input, Guid actor, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockPlanning(ct);
        var session = await Load(id, input.Version, ct);
        Guard.Require(session.Status == "draft", "Планировать можно только черновик.", 409);
        Guard.Require(await db.Vehicles.AnyAsync(x => x.Id == session.VehicleId && x.IsActive, ct), "Автомобиль отключён.", 409);
        var typeIds = session.Works.Select(w => w.WorkTypeId).ToArray();
        Guard.Require(await db.WorkTypes.CountAsync(w => typeIds.Contains(w.Id) && w.IsActive, ct) == typeIds.Length, "Вид работы отключён.", 409);
        await Assign(session, input.Slots, actor, ct);
        Touch(session);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return session;
    }

    private async Task Assign(MaintenanceSession session, SlotInput[]? slots, Guid actor, CancellationToken ct)
    {
        Guard.Require(slots is { Length: > 0 and <= 100 } && slots.All(s => s is not null && s.WorkTypeIds is { Length: > 0 }), "Укажите непустые слоты и их работы.");
        var all = slots!.SelectMany(s => s.WorkTypeIds).ToArray();
        var expected = session.Works.Select(w => w.WorkTypeId).ToHashSet();
        Guard.Require(all.Length == expected.Count && all.Distinct().Count() == all.Length && expected.SetEquals(all), "Каждая работа должна попасть ровно в один слот.");
        var created = new List<Reservation>();
        foreach (var slot in slots)
        {
            var works = session.Works.Where(w => slot.WorkTypeIds.Contains(w.WorkTypeId)).ToArray();
            var start = slot.StartsAt.ToUniversalTime();
            Guard.Require(start >= clock.GetUtcNow() && start.Year < 2200, "Планирование в прошлом или за пределами 2199 года запрещено.");
            var end = start.AddMinutes(works.Sum(w => w.PlannedDurationMinutes));
            Guard.Require(end - start <= TimeSpan.FromDays(1), "Один слот не может быть длиннее суток.");
            await Validate(slot.PostId, session.VehicleId, works, start, end, null, ct);
            Guard.Require(!created.Any(r => CalendarRules.Overlaps(new(r.StartsAt, r.EndsAt), new(start, end))), "Автомобиль не может одновременно находиться в нескольких слотах.", 409);
            var reservation = new Reservation { PostId = slot.PostId, SessionId = session.Id, VehicleId = session.VehicleId,
                StartsAt = start, EndsAt = end, CreatedBy = actor, CreatedAt = clock.GetUtcNow() };
            db.Reservations.Add(reservation); created.Add(reservation);
            // Persist principal before assigning the migration-owned composite foreign key.
            await db.SaveChangesAsync(ct);
            foreach (var work in works) work.ReservationId = reservation.Id;
        }
        session.Status = "planned";
    }

    public async Task<MaintenanceSession> Move(Guid id, MoveMaintenance input, CancellationToken ct)
    {
        Guard.Require(input.Slots is { Length: > 0 and <= 100 } && input.Slots.All(s => s is not null), "Укажите все слоты обслуживания.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockPlanning(ct);
        await db.Database.ExecuteSqlRawAsync("SET CONSTRAINTS ex_post_time, ex_vehicle_time DEFERRED", ct);
        var session = await Load(id, input.Version, ct);
        Guard.Require(session.Status == "planned", "Переносить можно только запланированное обслуживание.", 409);
        Guard.Require(await db.Vehicles.AnyAsync(v => v.Id == session.VehicleId && v.IsActive, ct), "Автомобиль отключён.", 409);
        var slots = await db.Reservations.Where(r => r.SessionId == id && r.CancelledAt == null).ToListAsync(ct);
        Guard.Require(slots.All(r => r.StartsAt > clock.GetUtcNow()), "Начавшееся обслуживание переносить нельзя.", 409);
        Guard.Require(input.Slots!.Select(s => s.SlotId).Distinct().Count() == slots.Count && slots.Count == input.Slots.Length && slots.All(s => input.Slots.Any(i => i.SlotId == s.Id)), "Передайте каждый слот ровно один раз.");
        foreach (var move in input.Slots)
        {
            var slot = slots.Single(s => s.Id == move.SlotId);
            var start = move.StartsAt.ToUniversalTime();
            Guard.Require(start >= clock.GetUtcNow() && start.Year < 2200, "Некорректное время переноса.");
            var works = session.Works.Where(w => w.ReservationId == slot.Id).ToArray();
            var end = start.AddMinutes(works.Sum(w => w.PlannedDurationMinutes));
            await Validate(move.PostId, session.VehicleId, works, start, end, id, ct);
            slot.PostId = move.PostId; slot.StartsAt = start; slot.EndsAt = end;
        }
        for (var i = 0; i < slots.Count; i++)
        for (var j = i + 1; j < slots.Count; j++)
            Guard.Require(!CalendarRules.Overlaps(new(slots[i].StartsAt, slots[i].EndsAt), new(slots[j].StartsAt, slots[j].EndsAt)), "Слоты автомобиля пересекаются.", 409);
        Touch(session);
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        return session;
    }

    public async Task<MaintenanceSession> Cancel(Guid id, int version, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockPlanning(ct);
        var session = await Load(id, version, ct);
        Guard.Require(session.Status is "draft" or "planned", "Обслуживание уже отменено или начато.", 409);
        var slots = await db.Reservations.Where(r => r.SessionId == id && r.CancelledAt == null).ToListAsync(ct);
        Guard.Require(slots.All(s => s.StartsAt > clock.GetUtcNow()), "Начавшееся обслуживание отменить нельзя.", 409);
        foreach (var slot in slots) slot.CancelledAt = clock.GetUtcNow();
        session.Status = "cancelled"; Touch(session);
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        return session;
    }

    public async Task<Reservation> Block(BlockInput input, Guid actor, CancellationToken ct)
    {
        Guard.Period(input.StartsAt, input.EndsAt);
        Guard.Require(input.StartsAt >= clock.GetUtcNow() && input.EndsAt.Year < 2200, "Блокировка должна начинаться в будущем.");
        var reason = Guard.Text(input.Reason, 2000, "reason");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockPlanning(ct);
        Guard.Require(await db.Posts.AnyAsync(p => p.Id == input.PostId, ct), "Пост не найден.", 404);
        Guard.Require(!await db.Reservations.AnyAsync(r => r.PostId == input.PostId && r.CancelledAt == null && r.StartsAt < input.EndsAt.ToUniversalTime() && r.EndsAt > input.StartsAt.ToUniversalTime(), ct), "Период занят.", 409);
        var block = new Reservation { Kind = "block", PostId = input.PostId, StartsAt = input.StartsAt.ToUniversalTime(), EndsAt = input.EndsAt.ToUniversalTime(), Reason = reason, CreatedBy = actor, CreatedAt = clock.GetUtcNow() };
        db.Reservations.Add(block); await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        return block;
    }
    public async Task<Reservation> MoveBlock(Guid id, MoveBlockInput input, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockPlanning(ct);
        var block = await db.Reservations.SingleOrDefaultAsync(r => r.Id == id && r.Kind == "block", ct) ?? throw new DomainError("Блокировка не найдена.", 404);
        Guard.Require(block.CancelledAt == null && block.StartsAt > clock.GetUtcNow(), "Начавшуюся или снятую блокировку переносить нельзя.", 409);
        Guard.Require(block.PostId == input.ExpectedPostId && block.StartsAt == input.ExpectedStartsAt && block.EndsAt == input.ExpectedEndsAt, "Блокировка изменена. Обновите расписание.", 409);
        var start = input.StartsAt.ToUniversalTime();
        Guard.Require(start >= clock.GetUtcNow() && start.Year < 2200, "Некорректное время переноса.");
        var end = start.Add(block.EndsAt - block.StartsAt);
        Guard.Period(start, end);
        Guard.Require(await db.Posts.AnyAsync(p => p.Id == input.PostId && p.IsActive, ct), "Активный пост не найден.", 404);
        Guard.Require(!await db.Reservations.AnyAsync(r => r.Id != id && r.PostId == input.PostId && r.CancelledAt == null && r.StartsAt < end && r.EndsAt > start, ct), "Период занят.", 409);
        block.PostId = input.PostId; block.StartsAt = start; block.EndsAt = end;
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        return block;
    }
    public async Task CancelBlock(Guid id, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockPlanning(ct);
        var block = await db.Reservations.SingleOrDefaultAsync(r => r.Id == id && r.Kind == "block", ct) ?? throw new DomainError("Блокировка не найдена.", 404);
        Guard.Require(block.StartsAt > clock.GetUtcNow(), "Начавшуюся блокировку нельзя удалять из истории.", 409);
        block.CancelledAt ??= clock.GetUtcNow();
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
    }

    private async Task Validate(Guid post, Guid vehicle, SessionWork[] works, DateTimeOffset start, DateTimeOffset end, Guid? excludingSession, CancellationToken ct)
    {
        Guard.Require(await db.Posts.AnyAsync(p => p.Id == post && p.IsActive, ct), "Активный пост не найден.", 404);
        var ids = works.Select(w => w.WorkTypeId).ToArray();
        Guard.Require(await db.PostWorkTypes.CountAsync(p => p.PostId == post && ids.Contains(p.WorkTypeId), ct) == ids.Length, "Пост не поддерживает все выбранные работы.");
        var hours = await db.WorkingHours.Where(h => h.PostId == post).ToArrayAsync(ct);
        Guard.Require(calendar.Fits(hours, start, end), "Интервал выходит за рабочее время поста.");
        Guard.Require(!await db.Reservations.AnyAsync(r => r.CancelledAt == null && (excludingSession == null || r.SessionId == null || r.SessionId != excludingSession) && (r.PostId == post || r.VehicleId == vehicle) && r.StartsAt < end && r.EndsAt > start, ct), "Пост или автомобиль уже занят в этом интервале.", 409);
    }
    private async Task<MaintenanceSession> Load(Guid id, int version, CancellationToken ct)
    {
        var session = await db.Sessions.Include(s => s.Works).SingleOrDefaultAsync(s => s.Id == id, ct) ?? throw new DomainError("Обслуживание не найдено.", 404);
        Guard.Require(session.Version == version, "Обслуживание изменено другим пользователем. Обновите данные.", 409);
        return session;
    }
    private void Touch(MaintenanceSession session) { session.Version++; session.UpdatedAt = clock.GetUtcNow(); }
}
