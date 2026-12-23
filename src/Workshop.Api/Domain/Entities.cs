namespace Workshop.Api.Domain;

public sealed class User
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string FullName { get; set; } = "";
    public string Email { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public string Role { get; set; } = "manager";
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
public sealed class Vehicle
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string? PlateNumber { get; set; }
    public string? Vin { get; set; }
    public string Brand { get; set; } = "";
    public string Model { get; set; } = "";
    public int? Year { get; set; }
    public bool IsActive { get; set; } = true;
}
public sealed class ServicePost
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;
}
public sealed class WorkType
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public int DefaultDurationMinutes { get; set; }
    public bool IsActive { get; set; } = true;
}
public sealed class PostWorkType
{
    public Guid PostId { get; set; }
    public Guid WorkTypeId { get; set; }
}
public sealed class WorkingHours
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PostId { get; set; }
    // ISO weekday: Monday=1 ... Sunday=7. Intervals never cross midnight.
    public int DayOfWeek { get; set; }
    public TimeOnly StartTime { get; set; }
    public TimeOnly EndTime { get; set; }
}
public sealed class MaintenanceSession
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid VehicleId { get; set; }
    public string Status { get; set; } = "draft";
    public string? Comment { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public int Version { get; set; } = 1;
    public List<SessionWork> Works { get; set; } = [];
}
public sealed class SessionWork
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid SessionId { get; set; }
    public Guid WorkTypeId { get; set; }
    public string NameSnapshot { get; set; } = "";
    public int PlannedDurationMinutes { get; set; }
    public Guid? ReservationId { get; set; }
}
// One occupancy ledger for both maintenance slots and post blocks.
public sealed class Reservation
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PostId { get; set; }
    public string Kind { get; set; } = "slot";
    public Guid? SessionId { get; set; }
    public Guid? VehicleId { get; set; }
    public DateTimeOffset StartsAt { get; set; }
    public DateTimeOffset EndsAt { get; set; }
    public string? Reason { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? CancelledAt { get; set; }
}
