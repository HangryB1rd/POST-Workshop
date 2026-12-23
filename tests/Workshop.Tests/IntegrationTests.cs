using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Workshop.Api.Domain;
using Workshop.Api.Features;
using Workshop.Api.Persistence;
using Workshop.Api.Scheduling;
using Xunit;

namespace Workshop.Tests;

public sealed class IntegrationFactAttribute : FactAttribute
{
    public IntegrationFactAttribute()
    { if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("TEST_DATABASE"))) Skip = "Set TEST_DATABASE to a PostgreSQL connection with CREATEDB permission."; }
}
public sealed class FrozenClock : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => new(2030, 1, 7, 0, 0, 0, TimeSpan.Zero);
}
public sealed class ApiFactory(string connection) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Database", connection);
        builder.UseSetting("Scheduling:TimeZone", "UTC");
        builder.ConfigureServices(s => { s.AddSingleton<RegistrationCaptcha, TestCaptcha>(); s.RemoveAll<TimeProvider>(); s.AddSingleton<TimeProvider>(new FrozenClock()); });
    }
}
public sealed record SeedData(Guid Actor, Guid Vehicle, Guid OtherVehicle, Guid Work, Guid OtherWork, Guid Post, Guid OtherPost);

public sealed class DatabaseFixture : IAsyncLifetime
{
    private readonly string name = "workshop_test_" + Guid.NewGuid().ToString("N");
    private string? admin;
    public string Connection { get; private set; } = "";
    public ApiFactory Factory { get; private set; } = null!;
    public HttpClient Client { get; private set; } = null!;
    public Guid AdminId { get; private set; }
    public async Task InitializeAsync()
    {
        admin = Environment.GetEnvironmentVariable("TEST_DATABASE");
        if (string.IsNullOrEmpty(admin)) return;
        await using (var c = new NpgsqlConnection(admin))
        { await c.OpenAsync(); await new NpgsqlCommand($"CREATE DATABASE {name}", c).ExecuteNonQueryAsync(); }
        Connection = new NpgsqlConnectionStringBuilder(admin) { Database = name }.ConnectionString;
        await using (var db = Db())
        {
            await db.Database.MigrateAsync();
            var user = new User { Email = "test@example.test", FullName = "Test Admin", Role = "admin" };
            user.PasswordHash = new Microsoft.AspNetCore.Identity.PasswordHasher<User>().HashPassword(user, "Test-password-123!");
            db.Users.Add(user); await db.SaveChangesAsync(); AdminId = user.Id;
        }
        Factory = new ApiFactory(Connection);
        Client = await Login("test@example.test", "Test-password-123!");
    }
    public WorkshopDb Db() => new(new DbContextOptionsBuilder<WorkshopDb>().UseNpgsql(Connection).Options);
    public async Task<HttpClient> Login(string email, string password)
    {
        var client = Factory.CreateClient(new() { HandleCookies = true });
        await Csrf(client);
        var response = await client.PostAsJsonAsync("/api/auth/login", new { email, password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await Csrf(client); return client;
    }
    public static async Task Csrf(HttpClient client)
    {
        var token = await client.GetFromJsonAsync<JsonElement>("/api/auth/csrf");
        client.DefaultRequestHeaders.Remove("X-CSRF-TOKEN");
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", token.GetProperty("token").GetString());
    }
    public async Task<SeedData> Seed()
    {
        await using var db = Db();
        var vehicle = new Vehicle { Brand = "Test", Model = "A" };
        var otherVehicle = new Vehicle { Brand = "Test", Model = "B" };
        var work = new WorkType { Name = Guid.NewGuid().ToString(), DefaultDurationMinutes = 60 };
        var otherWork = new WorkType { Name = Guid.NewGuid().ToString(), DefaultDurationMinutes = 30 };
        var post = new ServicePost { Name = Guid.NewGuid().ToString() };
        var otherPost = new ServicePost { Name = Guid.NewGuid().ToString() };
        db.AddRange(vehicle, otherVehicle, work, otherWork, post, otherPost);
        await db.SaveChangesAsync();
        foreach (var p in new[] { post, otherPost })
        {
            db.PostWorkTypes.AddRange(new PostWorkType { PostId = p.Id, WorkTypeId = work.Id }, new PostWorkType { PostId = p.Id, WorkTypeId = otherWork.Id });
            db.WorkingHours.AddRange(new WorkingHours { PostId = p.Id, DayOfWeek = 1, StartTime = new(8, 0), EndTime = new(12, 0) }, new WorkingHours { PostId = p.Id, DayOfWeek = 1, StartTime = new(13, 0), EndTime = new(18, 0) });
        }
        await db.SaveChangesAsync();
        return new(AdminId, vehicle.Id, otherVehicle.Id, work.Id, otherWork.Id, post.Id, otherPost.Id);
    }
    public async Task DisposeAsync()
    {
        if (string.IsNullOrEmpty(admin)) return;
        Client?.Dispose(); if (Factory is not null) await Factory.DisposeAsync();
        NpgsqlConnection.ClearAllPools();
        await using var c = new NpgsqlConnection(admin); await c.OpenAsync();
        // Name is generated locally above; never drop the user-supplied database.
        await new NpgsqlCommand($"DROP DATABASE IF EXISTS {name} WITH (FORCE)", c).ExecuteNonQueryAsync();
    }
}

public class IntegrationTests(DatabaseFixture f) : IClassFixture<DatabaseFixture>
{
    [IntegrationFact]
    public async Task Block_move_preserves_duration_and_rejects_conflict_and_stale_input()
    {
        var d = await f.Seed();
        var response = await f.Client.PostAsJsonAsync("/api/post-blocks", new BlockInput(d.Post, At(9), At(10), "Equipment"));
        response.EnsureSuccessStatusCode();
        var block = (await response.Content.ReadFromJsonAsync<Reservation>())!;
        var move = new MoveBlockInput(d.OtherPost, At(11), d.Post, At(9), At(10));
        var moved = await f.Client.PutAsJsonAsync($"/api/post-blocks/{block.Id}", move);
        moved.EnsureSuccessStatusCode();
        var saved = (await moved.Content.ReadFromJsonAsync<Reservation>())!;
        Assert.Equal(At(12), saved.EndsAt);
        Assert.Equal("Equipment", saved.Reason);
        Assert.Equal(HttpStatusCode.Conflict, (await f.Client.PutAsJsonAsync($"/api/post-blocks/{block.Id}", move)).StatusCode);
        (await f.Client.PostAsJsonAsync("/api/post-blocks", new BlockInput(d.Post, At(14), At(15), "Busy"))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await f.Client.PutAsJsonAsync($"/api/post-blocks/{block.Id}", new MoveBlockInput(d.Post, At(14), d.OtherPost, At(11), At(12)))).StatusCode);
        await using var db = f.Db();
        var unchanged = await db.Reservations.SingleAsync(r => r.Id == block.Id);
        Assert.Equal(d.OtherPost, unchanged.PostId);
        Assert.Equal(At(11), unchanged.StartsAt);
    }

    [IntegrationFact]
    public async Task Registration_validates_confirmation_and_limits_repeated_requests()
    {
        using var client = f.Factory.CreateClient();
        await DatabaseFixture.Csrf(client);
        const string password = "Local-test-password-123";
        var email = $"qa-{Guid.NewGuid():N}@example.test";
        async Task<HttpResponseMessage> Register(string confirmation)
        {
            var puzzle = await client.GetFromJsonAsync<RegistrationCaptcha.Puzzle>("/api/auth/challenge");
            return await client.PostAsJsonAsync("/api/auth/register",
            new { fullName = "Test manager", email, password, confirmPassword = confirmation, captchaId = puzzle!.Id, captchaCode = TestCaptcha.Code });
        }

        Assert.Equal(HttpStatusCode.BadRequest, (await Register("mismatch")).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await Register(password)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Register(password)).StatusCode);
        using var loggedIn = await f.Login(email, password);
        var me = await loggedIn.GetFromJsonAsync<JsonElement>("/api/auth/me");
        Assert.Equal("manager", me.GetProperty("role").GetString());
        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.Conflict, (await Register(password)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Register(password)).StatusCode);
        await using var db = f.Db();
        Assert.Equal(1, await db.Users.CountAsync(u => u.Email == email));
    }

    private static DateTimeOffset At(int hour, int minute = 0) => new(2030, 1, 7, hour, minute, 0, TimeSpan.Zero);
    private static CreateMaintenance Input(SeedData s, int hour = 9, Guid? vehicle = null, Guid? post = null) =>
        new(vehicle ?? s.Vehicle, null, [new(s.Work, null)], [new(post ?? s.Post, At(hour), [s.Work])]);
    private async Task<MaintenanceSession> Create(CreateMaintenance input)
    {
        var response = await f.Client.PostAsJsonAsync("/api/maintenance", input);
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<MaintenanceSession>())!;
    }

    [IntegrationFact]
    public async Task Multi_post_session_is_visible_in_schedule_and_duration_is_a_snapshot()
    {
        var s = await f.Seed();
        var session = await Create(new(s.Vehicle, "Two posts", [new(s.Work, null), new(s.OtherWork, null)], [new(s.Post, At(9), [s.Work]), new(s.OtherPost, At(10), [s.OtherWork])]));
        await using var db = f.Db();
        var slots = await db.Reservations.Where(r => r.SessionId == session.Id).OrderBy(r => r.StartsAt).ToArrayAsync();
        Assert.Equal(2, slots.Length); Assert.Equal(At(10), slots[0].EndsAt); Assert.Equal(At(10, 30), slots[1].EndsAt);
        var type = await db.WorkTypes.FindAsync(s.Work); type!.DefaultDurationMinutes = 120; await db.SaveChangesAsync();
        Assert.Equal(60, (await db.SessionWorks.SingleAsync(w => w.SessionId == session.Id && w.WorkTypeId == s.Work)).PlannedDurationMinutes);
        var response = await f.Client.GetFromJsonAsync<JsonElement>("/api/schedule?from=2030-01-07T09:30:00Z&to=2030-01-07T11:00:00Z");
        var post = response.GetProperty("posts").EnumerateArray().Single(p => p.GetProperty("id").GetGuid() == s.Post);
        Assert.Single(post.GetProperty("slots").EnumerateArray());
        Assert.Equal("2030-01-07T09:00:00+00:00", post.GetProperty("slots")[0].GetProperty("startsAt").GetString());
    }

    [IntegrationFact]
    public async Task Concurrent_http_requests_have_exactly_one_winner_for_post_and_vehicle()
    {
        foreach (var sameVehicle in new[] { false, true })
        {
            var s = await f.Seed();
            var requests = new[] { Input(s), Input(s, vehicle: sameVehicle ? s.Vehicle : s.OtherVehicle, post: sameVehicle ? s.OtherPost : s.Post) };
            var responses = await Task.WhenAll(requests.Select(i => f.Client.PostAsJsonAsync("/api/maintenance", i)));
            Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
            Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Conflict);
            await using var db = f.Db();
            Assert.Single(await db.Reservations.Where(r => r.PostId == s.Post || r.PostId == s.OtherPost).ToArrayAsync());
            Assert.Single(await db.Sessions.Where(x => x.VehicleId == s.Vehicle || x.VehicleId == s.OtherVehicle).ToArrayAsync());
        }
    }

    [IntegrationFact]
    public async Task Database_exclusion_protects_writers_that_bypass_application_lock()
    {
        var s = await f.Seed();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<bool> Insert()
        {
            await using var db = f.Db();
            db.Reservations.Add(new() { PostId = s.Post, Kind = "block", StartsAt = At(9), EndsAt = At(10), Reason = "Concurrent", CreatedBy = s.Actor });
            await gate.Task;
            try { await db.SaveChangesAsync(); return true; }
            catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: "23P01" }) { return false; }
            // Concurrent exclusion checks can deadlock; PostgreSQL aborts one writer safely.
            catch (InvalidOperationException e) when (e.InnerException is DbUpdateException { InnerException: PostgresException { SqlState: "40P01" } }) { return false; }
        }
        var one = Insert(); var two = Insert(); gate.SetResult();
        var outcomes = await Task.WhenAll(one, two);
        Assert.Equal(new[] { false, true }, outcomes.Order().ToArray());
        var session = new MaintenanceSession { VehicleId = s.Vehicle, CreatedBy = s.Actor };
        await using var check = f.Db(); check.Sessions.Add(session); await check.SaveChangesAsync();
        check.Reservations.Add(new() { PostId = s.Post, SessionId = session.Id, VehicleId = s.Vehicle, StartsAt = At(9), EndsAt = At(10), CreatedBy = s.Actor });
        var error = await Assert.ThrowsAsync<DbUpdateException>(() => check.SaveChangesAsync());
        Assert.Equal("23P01", ((PostgresException)error.InnerException!).SqlState);
    }

    [IntegrationFact]
    public async Task Foreign_keys_reject_work_from_another_session_and_wrong_vehicle()
    {
        var s = await f.Seed(); var planned = await Create(Input(s));
        var draft = await Create(new(s.OtherVehicle, null, [new(s.Work, null)], []));
        await using (var db = f.Db())
        {
            var slot = await db.Reservations.SingleAsync(r => r.SessionId == planned.Id);
            var work = await db.SessionWorks.SingleAsync(w => w.SessionId == draft.Id);
            work.ReservationId = slot.Id;
            var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            Assert.Equal("23503", ((PostgresException)error.InnerException!).SqlState);
        }
        await using (var db = f.Db())
        {
            db.Reservations.Add(new() { PostId = s.OtherPost, SessionId = planned.Id, VehicleId = s.OtherVehicle, StartsAt = At(11), EndsAt = At(12), CreatedBy = s.Actor });
            var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            Assert.Equal("23503", ((PostgresException)error.InnerException!).SqlState);
        }
    }

    [IntegrationFact]
    public async Task Move_is_atomic_versioned_and_cancel_releases_time()
    {
        var s = await f.Seed(); var session = await Create(Input(s));
        await using var db = f.Db(); var slot = await db.Reservations.AsNoTracking().SingleAsync(r => r.SessionId == session.Id);
        var block = await f.Client.PostAsJsonAsync("/api/post-blocks", new BlockInput(s.OtherPost, At(10), At(11), "Repair")); Assert.Equal(HttpStatusCode.Created, block.StatusCode);
        var badMove = await f.Client.PutAsJsonAsync($"/api/maintenance/{session.Id}/schedule", new MoveMaintenance(1, [new(slot.Id, s.OtherPost, At(10))])); Assert.Equal(HttpStatusCode.Conflict, badMove.StatusCode);
        Assert.Equal(At(9), (await db.Reservations.AsNoTracking().SingleAsync(r => r.Id == slot.Id)).StartsAt);
        var goodMove = await f.Client.PutAsJsonAsync($"/api/maintenance/{session.Id}/schedule", new MoveMaintenance(1, [new(slot.Id, s.Post, At(10))])); Assert.Equal(HttpStatusCode.OK, goodMove.StatusCode);
        var stale = await f.Client.PostAsJsonAsync($"/api/maintenance/{session.Id}/cancel", new VersionInput(1)); Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        var cancel = await f.Client.PostAsJsonAsync($"/api/maintenance/{session.Id}/cancel", new VersionInput(2)); Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);
        await Create(Input(s, hour: 10));
    }

    [IntegrationFact]
    public async Task Deferred_constraints_allow_atomic_swap_of_two_slots()
    {
        var s = await f.Seed();
        var session = await Create(new(s.Vehicle, null, [new(s.Work, 60), new(s.OtherWork, 60)], [new(s.Post, At(9), [s.Work]), new(s.Post, At(10), [s.OtherWork])]));
        await using var db = f.Db();
        var slots = await db.Reservations.AsNoTracking().Where(r => r.SessionId == session.Id).OrderBy(r => r.StartsAt).ToArrayAsync();
        var move = new MoveMaintenance(1, [new(slots[0].Id, s.Post, At(10)), new(slots[1].Id, s.Post, At(9))]);
        var response = await f.Client.PutAsJsonAsync($"/api/maintenance/{session.Id}/schedule", move);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        Assert.Equal(At(10), (await db.Reservations.AsNoTracking().SingleAsync(r => r.Id == slots[0].Id)).StartsAt);
        Assert.Equal(At(9), (await db.Reservations.AsNoTracking().SingleAsync(r => r.Id == slots[1].Id)).StartsAt);
    }

    [IntegrationFact]
    public async Task Draft_can_be_planned_and_multiple_works_share_one_slot()
    {
        var s = await f.Seed();
        var session = await Create(new(s.Vehicle, null, [new(s.Work, null), new(s.OtherWork, 45)], []));
        Assert.Equal("draft", session.Status);
        var response = await f.Client.PostAsJsonAsync($"/api/maintenance/{session.Id}/plan", new PlanMaintenance(1, [new(s.Post, At(9), [s.Work, s.OtherWork])]));
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        await using var db = f.Db(); var slot = await db.Reservations.SingleAsync(r => r.SessionId == session.Id);
        Assert.Equal(At(10, 45), slot.EndsAt);
        Assert.Equal(2, await db.SessionWorks.CountAsync(w => w.ReservationId == slot.Id));
    }

    [IntegrationFact]
    public async Task Lunch_capability_missing_vehicle_and_bad_interval_are_rejected()
    {
        var s = await f.Seed();
        var lunch = Input(s) with { Works = [new(s.Work, 120)], Slots = [new(s.Post, At(11), [s.Work])] };
        Assert.Equal(HttpStatusCode.BadRequest, (await f.Client.PostAsJsonAsync("/api/maintenance", lunch)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await f.Client.PostAsJsonAsync("/api/maintenance", Input(s, vehicle: Guid.NewGuid()))).StatusCode);
        await using var db = f.Db(); await db.PostWorkTypes.Where(p => p.PostId == s.Post).ExecuteDeleteAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await f.Client.PostAsJsonAsync("/api/maintenance", Input(s))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await f.Client.PostAsJsonAsync("/api/post-blocks", new BlockInput(s.Post, At(10), At(9), "Bad"))).StatusCode);
        Assert.False(await db.Sessions.AnyAsync(x => x.VehicleId == s.Vehicle));
    }

    [IntegrationFact]
    public async Task Availability_accounts_for_blocks_vehicle_and_lunch()
    {
        var s = await f.Seed(); await Create(Input(s, post: s.OtherPost));
        var block = await f.Client.PostAsJsonAsync("/api/post-blocks", new BlockInput(s.Post, At(10), At(11), "Repair")); Assert.Equal(HttpStatusCode.Created, block.StatusCode);
        var result = await f.Client.GetFromJsonAsync<JsonElement>($"/api/availability?from=2030-01-07T08:00:00Z&to=2030-01-07T14:00:00Z&workTypeIds={s.Work}&vehicleId={s.Vehicle}");
        var intervals = result.GetProperty("posts").EnumerateArray().Single(p => p.GetProperty("id").GetGuid() == s.Post).GetProperty("intervals");
        Assert.Equal(3, intervals.GetArrayLength());
        Assert.Equal([At(8), At(11), At(13)], intervals.EnumerateArray().Select(i => i.GetProperty("startsAt").GetDateTimeOffset()).ToArray());
    }

    [IntegrationFact]
    public async Task Authorization_csrf_and_admin_configuration_work_end_to_end()
    {
        using var anonymous = f.Factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/schedule?from=2030-01-07T08:00:00Z&to=2030-01-07T14:00:00Z")).StatusCode);
        var noCsrf = await anonymous.PostAsJsonAsync("/api/auth/login", new { email = "test@example.test", password = "Test-password-123!" });
        Assert.Equal(HttpStatusCode.BadRequest, noCsrf.StatusCode);
        var email = $"{Guid.NewGuid():N}@example.test";
        var userResponse = await f.Client.PostAsJsonAsync("/api/users", new CatalogEndpoints.UserInput("Manager", email, "Manager-password-123!", "manager")); Assert.Equal(HttpStatusCode.Created, userResponse.StatusCode);
        using var manager = await f.Login(email, "Manager-password-123!");
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PostAsJsonAsync("/api/posts", new CatalogEndpoints.PostInput("Forbidden", null))).StatusCode);
        var postResponse = await f.Client.PostAsJsonAsync("/api/posts", new CatalogEndpoints.PostInput(Guid.NewGuid().ToString(), null));
        var post = (await postResponse.Content.ReadFromJsonAsync<ServicePost>())!;
        var settings = new CatalogEndpoints.SettingsInput([], [new(1, new(8, 0), new(12, 0)), new(1, new(13, 0), new(18, 0))], true);
        Assert.Equal(HttpStatusCode.NoContent, (await f.Client.PutAsJsonAsync($"/api/posts/{post.Id}/settings", settings)).StatusCode);
        await using var db = f.Db(); Assert.False(db.Database.HasPendingModelChanges());
    }
}
