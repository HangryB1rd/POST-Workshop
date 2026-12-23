using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Workshop.Api.Features;
using Workshop.Api.Persistence;
using Workshop.Api.Scheduling;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddDbContext<WorkshopDb>(o => o.UseNpgsql(builder.Configuration.GetConnectionString("Database") ?? "Host=localhost;Port=5432;Database=workshop;Username=workshop"));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(new CalendarRules(TimeZoneInfo.FindSystemTimeZoneById(builder.Configuration["Scheduling:TimeZone"] ?? "Europe/Moscow")));
builder.Services.AddScoped<PlanningService>();
builder.Services.AddWorkshopAuth(builder.Environment.IsDevelopment() || builder.Environment.IsEnvironment("Testing"));
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ApiExceptionHandler>();
builder.Services.AddOpenApi();
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new StrictDateTimeOffsetConverter()));
var app = builder.Build();

if (args.Contains("--migrate"))
{
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<WorkshopDb>().Database.MigrateAsync();
    await AuthEndpoints.Bootstrap(scope.ServiceProvider, app.Configuration);
    return;
}

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
// CSRF also protects login. Fetch a new token after login because identity changed.
app.Use(async (context, next) => {
    if (context.Request.Path.StartsWithSegments("/api") && !HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method) && !HttpMethods.IsOptions(context.Request.Method))
        await context.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(context);
    await next(context);
});
if (app.Environment.IsDevelopment()) app.MapOpenApi();
app.MapGet("/health/live", () => Results.Ok(new { status = "ok" }));
app.MapGet("/health/ready", async (WorkshopDb db, CancellationToken ct) => {
    try { await db.Posts.AsNoTracking().Take(1).ToArrayAsync(ct); return Results.Ok(new { status = "ready" }); }
    catch (Exception e) when (e is NpgsqlException or InvalidOperationException) { return Results.Problem(statusCode: 503, title: "Database is unavailable or not migrated."); }
});
app.MapAuth(); app.MapCatalog(); app.MapSchedule();
app.Run();

public partial class Program;

public sealed class StrictDateTimeOffsetConverter : JsonConverter<DateTimeOffset>
{
    public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.String) throw new JsonException("Expected ISO 8601 timestamp.");
        try { return ScheduleEndpoints.Boundary(reader.GetString()); }
        catch (DomainError e) { throw new JsonException(e.Message); }
    }
    public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options) => writer.WriteStringValue(value);
}
public sealed class ApiExceptionHandler(IProblemDetailsService problems, ILogger<ApiExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken ct)
    {
        var pg = exception as PostgresException ?? (exception as DbUpdateException)?.InnerException as PostgresException;
        var (status, title) = exception switch {
            DomainError e => (e.Status, e.Message),
            AntiforgeryValidationException => (400, "Отсутствует или неверен CSRF token."),
            BadHttpRequestException => (400, "Некорректное тело или параметры запроса."),
            DbUpdateConcurrencyException => (409, "Данные изменены другим пользователем."),
            _ when pg?.SqlState == "23P01" => (409, "Интервал пересекается с существующим резервированием."),
            _ when pg?.SqlState == "23505" => (409, "Запись с таким уникальным значением уже существует."),
            _ when pg?.SqlState is "23503" or "23514" or "22001" or "23502" => (400, "Нарушено ограничение целостности данных."),
            _ => (500, "Внутренняя ошибка сервера.")
        };
        if (status == 500) logger.LogError(exception, "Unhandled API failure");
        context.Response.StatusCode = status;
        await problems.WriteAsync(new ProblemDetailsContext { HttpContext = context, ProblemDetails = new() { Status = status, Title = title, Extensions = { ["traceId"] = context.TraceIdentifier } } });
        return true;
    }
}
