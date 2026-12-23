namespace Workshop.Api.Scheduling;

public sealed record WorkInput(Guid WorkTypeId, int? DurationMinutes);
public sealed record SlotInput(Guid PostId, DateTimeOffset StartsAt, Guid[] WorkTypeIds);
public sealed record CreateMaintenance(Guid VehicleId, string? Comment, WorkInput[] Works, SlotInput[] Slots);
public sealed record PlanMaintenance(int Version, SlotInput[] Slots);
public sealed record MoveSlot(Guid SlotId, Guid PostId, DateTimeOffset StartsAt);
public sealed record MoveMaintenance(int Version, MoveSlot[] Slots);
public sealed record VersionInput(int Version);
public sealed record BlockInput(Guid PostId, DateTimeOffset StartsAt, DateTimeOffset EndsAt, string Reason);
public sealed record MoveBlockInput(Guid PostId, DateTimeOffset StartsAt, Guid ExpectedPostId, DateTimeOffset ExpectedStartsAt, DateTimeOffset ExpectedEndsAt);
public sealed record TimeInterval(DateTimeOffset StartsAt, DateTimeOffset EndsAt);
public sealed class DomainError(string message, int status = 400) : Exception(message)
{
    public int Status { get; } = status;
}

public static class Guard
{
    public static void Require([System.Diagnostics.CodeAnalysis.DoesNotReturnIf(false)] bool condition, string message, int status = 400)
    { if (!condition) throw new DomainError(message, status); }
    public static string Text(string? value, int max, string name)
    {
        Require(!string.IsNullOrWhiteSpace(value) && value.Trim().Length <= max, $"Некорректное поле {name} (1..{max} символов).");
        return value!.Trim();
    }
    public static void Period(DateTimeOffset from, DateTimeOffset to)
        => Require(from.Year >= 1886 && to.Year < 2200 && from < to && to - from <= TimeSpan.FromDays(31), "Период должен быть положительным, не более 31 дня, в пределах 1886..2199 годов.");
}
