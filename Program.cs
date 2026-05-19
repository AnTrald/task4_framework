using FrameworksPrac4.HealthChecks;
using FrameworksPrac4.Middleware;
using FrameworksPrac4.Models;
using FrameworksPrac4.Services;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;

var builder = WebApplication.CreateBuilder(args);

builder.Logging.ClearProviders();
builder.Logging.AddSimpleConsole(opts =>
{
    // opts.IncludeScopes   = true;
    opts.SingleLine      = true;
    opts.TimestampFormat = "HH:mm:ss ";
});

builder.Services.AddSingleton<BookingMetrics>();
builder.Services.AddSingleton<BookingService>();

builder.Services.AddHealthChecks()
    .AddCheck<BookingReadinessCheck>("booking-readiness", tags: new[] { "ready" });

var app = builder.Build();

app.UseMiddleware<CorrelationIdMiddleware>();

app.MapGet("/health/live", () => Results.Ok(new { status = "Healthy" }))
   .WithName("Liveness");

app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate         = check => check.Tags.Contains("ready"),
    ResultStatusCodes =
    {
        [HealthStatus.Healthy]   = StatusCodes.Status200OK,
        [HealthStatus.Degraded]  = StatusCodes.Status503ServiceUnavailable,
        [HealthStatus.Unhealthy] = StatusCodes.Status503ServiceUnavailable,
    }
});


app.MapGet("/metrics", (BookingMetrics metrics) => Results.Ok(metrics.GetSnapshot()));

app.MapPost("/api/booking/advance", async (BookingRequest req, HttpContext ctx, BookingService svc) =>
{
    var correlationId = ctx.Items[CorrelationIdMiddleware.ItemsKey]?.ToString()
                     ?? Guid.NewGuid().ToString();

    var (result, isReplay) = await svc.AdvanceAsync(req, correlationId);
    var state = svc.GetState(req.ProcessKey);

    var response = new BookingResponse
    {
        ProcessKey         = req.ProcessKey,
        Status             = state?.Status ?? BookingStatus.Pending,
        ExecutedStep       = result.ExecutedStep,
        CorrelationId      = correlationId,
        Message            = result.Message,
        IsIdempotentReplay = isReplay
    };

    return result.Success || isReplay
        ? Results.Ok(response)
        : Results.UnprocessableEntity(response);
});

app.MapGet("/api/booking/{processKey}", (string processKey, BookingService svc) =>
{
    var state = svc.GetState(processKey);
    return state is not null
        ? Results.Ok(state)
        : Results.NotFound(new { message = $"Process '{processKey}' not found." });
});

app.Run();
