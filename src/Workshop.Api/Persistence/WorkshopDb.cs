using Microsoft.EntityFrameworkCore;
using Workshop.Api.Domain;

namespace Workshop.Api.Persistence;

public sealed class WorkshopDb(DbContextOptions<WorkshopDb> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Vehicle> Vehicles => Set<Vehicle>();
    public DbSet<ServicePost> Posts => Set<ServicePost>();
    public DbSet<WorkType> WorkTypes => Set<WorkType>();
    public DbSet<PostWorkType> PostWorkTypes => Set<PostWorkType>();
    public DbSet<WorkingHours> WorkingHours => Set<WorkingHours>();
    public DbSet<MaintenanceSession> Sessions => Set<MaintenanceSession>();
    public DbSet<SessionWork> SessionWorks => Set<SessionWork>();
    public DbSet<Reservation> Reservations => Set<Reservation>();

    protected override void OnModelCreating(ModelBuilder m)
    {
        m.HasPostgresExtension("btree_gist");
        m.Entity<User>(b => {
            b.ToTable("users", t => {
                t.HasCheckConstraint("ck_user_role", "role IN ('admin','manager')");
                t.HasCheckConstraint("ck_user_email", "email = lower(btrim(email)) AND length(email) > 3");
                t.HasCheckConstraint("ck_user_name", "length(btrim(full_name)) > 0");
            });
            b.HasKey(x => x.Id); b.HasIndex(x => x.Email).IsUnique();
            b.Property(x => x.Email).HasMaxLength(254);
            b.Property(x => x.FullName).HasMaxLength(200);
            b.Property(x => x.Role).HasMaxLength(20);
        });
        m.Entity<Vehicle>(b => {
            b.ToTable("vehicles", t => {
                t.HasCheckConstraint("ck_vehicle_year", "year IS NULL OR year BETWEEN 1886 AND 2200");
                t.HasCheckConstraint("ck_vehicle_vin", "vin IS NULL OR vin ~ '^[A-HJ-NPR-Z0-9]{17}$'");
                t.HasCheckConstraint("ck_vehicle_plate", "plate_number IS NULL OR (plate_number = upper(btrim(plate_number)) AND length(plate_number) > 0)");
                t.HasCheckConstraint("ck_vehicle_name", "length(btrim(brand)) > 0 AND length(btrim(model)) > 0");
            });
            b.HasKey(x => x.Id); b.HasIndex(x => x.Vin).IsUnique(); b.HasIndex(x => x.PlateNumber);
            b.Property(x => x.Vin).HasMaxLength(17); b.Property(x => x.PlateNumber).HasMaxLength(32);
            b.Property(x => x.Brand).HasMaxLength(100); b.Property(x => x.Model).HasMaxLength(100);
        });
        m.Entity<ServicePost>(b => {
            b.ToTable("service_posts", t => t.HasCheckConstraint("ck_post_name", "length(btrim(name)) > 0"));
            b.HasKey(x => x.Id); b.HasIndex(x => x.Name).IsUnique(); b.Property(x => x.Name).HasMaxLength(100);
            b.Property(x => x.Description).HasMaxLength(2000);
        });
        m.Entity<WorkType>(b => {
            b.ToTable("work_types", t => {
                t.HasCheckConstraint("ck_work_duration", "default_duration_minutes BETWEEN 1 AND 1440");
                t.HasCheckConstraint("ck_work_name", "length(btrim(name)) > 0");
            });
            b.HasKey(x => x.Id); b.HasIndex(x => x.Name).IsUnique(); b.Property(x => x.Name).HasMaxLength(200);
            b.Property(x => x.Description).HasMaxLength(2000);
        });
        m.Entity<PostWorkType>(b => {
            b.ToTable("post_work_types"); b.HasKey(x => new { x.PostId, x.WorkTypeId });
            b.HasOne<ServicePost>().WithMany().HasForeignKey(x => x.PostId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<WorkType>().WithMany().HasForeignKey(x => x.WorkTypeId).OnDelete(DeleteBehavior.Restrict);
        });
        m.Entity<WorkingHours>(b => {
            b.ToTable("post_working_hours", t => {
                t.HasCheckConstraint("ck_hours_day", "day_of_week BETWEEN 1 AND 7");
                t.HasCheckConstraint("ck_hours_range", "start_time < end_time");
            });
            b.HasKey(x => x.Id); b.HasIndex(x => new { x.PostId, x.DayOfWeek });
            b.HasOne<ServicePost>().WithMany().HasForeignKey(x => x.PostId).OnDelete(DeleteBehavior.Restrict);
        });
        m.Entity<MaintenanceSession>(b => {
            b.ToTable("maintenance_sessions", t => {
                t.HasCheckConstraint("ck_session_status", "status IN ('draft','planned','in_progress','completed','cancelled')");
                t.HasCheckConstraint("ck_session_version", "version > 0");
                t.HasCheckConstraint("ck_session_timestamps", "updated_at >= created_at");
            });
            b.HasKey(x => x.Id); b.HasAlternateKey(x => new { x.Id, x.VehicleId });
            b.Property(x => x.Status).HasMaxLength(20); b.Property(x => x.Comment).HasMaxLength(2000);
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasOne<Vehicle>().WithMany().HasForeignKey(x => x.VehicleId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedBy).OnDelete(DeleteBehavior.Restrict);
        });
        m.Entity<Reservation>(b => {
            b.ToTable("reservations", t => {
                t.HasCheckConstraint("ck_reservation_range", "starts_at < ends_at");
                t.HasCheckConstraint("ck_reservation_kind", "(kind = 'slot' AND session_id IS NOT NULL AND vehicle_id IS NOT NULL AND reason IS NULL) OR (kind = 'block' AND session_id IS NULL AND vehicle_id IS NULL AND length(btrim(reason)) > 0 AND reason IS NOT NULL)");
            });
            b.HasKey(x => x.Id);
            // PostgreSQL UNIQUE allows nullable session_id; unlike an EF alternate key.
            b.HasIndex(x => new { x.SessionId, x.Id }).IsUnique();
            b.Property(x => x.Kind).HasMaxLength(10); b.Property(x => x.Reason).HasMaxLength(2000);
            b.HasIndex(x => new { x.PostId, x.StartsAt }); b.HasIndex(x => new { x.VehicleId, x.StartsAt });
            b.HasOne<ServicePost>().WithMany().HasForeignKey(x => x.PostId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedBy).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<MaintenanceSession>().WithMany().HasForeignKey(x => new { x.SessionId, x.VehicleId })
                .HasPrincipalKey(x => new { x.Id, x.VehicleId }).OnDelete(DeleteBehavior.Restrict);
        });
        m.Entity<SessionWork>(b => {
            b.ToTable("session_works", t => {
                t.HasCheckConstraint("ck_session_work_duration", "planned_duration_minutes BETWEEN 1 AND 1440");
                t.HasCheckConstraint("ck_session_work_name", "length(btrim(name_snapshot)) > 0");
            });
            b.HasKey(x => x.Id); b.Property(x => x.NameSnapshot).HasMaxLength(200);
            b.HasIndex(x => new { x.SessionId, x.WorkTypeId }).IsUnique();
            b.HasIndex(x => new { x.SessionId, x.ReservationId });
            b.HasOne<MaintenanceSession>().WithMany(x => x.Works).HasForeignKey(x => x.SessionId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<WorkType>().WithMany().HasForeignKey(x => x.WorkTypeId).OnDelete(DeleteBehavior.Restrict);
            // Composite nullable FK to reservations is installed by migration SQL, avoiding
            // EF's non-null alternate-key requirement for the block discriminator case.
        });
        foreach (var entity in m.Model.GetEntityTypes())
        foreach (var property in entity.GetProperties())
            property.SetColumnName(System.Text.RegularExpressions.Regex.Replace(property.Name, "([a-z0-9])([A-Z])", "$1_$2").ToLowerInvariant());
    }

    public Task<int> LockPlanning(CancellationToken ct) =>
        Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(73120491)", ct);
}
