using backend.Api;
using backend.Hasse;
using backend.MinGolf;
using backend.Rounds;
using backend.Sessions;
using Microsoft.ApplicationInsights.Channel;
using Microsoft.ApplicationInsights.Extensibility;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.Azure.Cosmos;

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;
var debugTrace = config.GetValue("Chat:DebugTrace", builder.Environment.IsDevelopment());

builder.Services.AddApplicationInsightsTelemetry();
builder.Services.AddSingleton<ITelemetryInitializer, AuthenticatedUserInitializer>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddMemoryCache();
builder.Services.AddSingleton(new CosmosClient(config["CosmosDB:URL"], config["CosmosDB:PrimaryKey"]));
builder.Services.AddSingleton<RoundStore>();
builder.Services.AddSingleton<SessionStore>();
builder.Services.AddSingleton<HasseChat>();
builder.Services.AddSingleton(new ChatOptions(config.GetValue("Chat:MaxQuestionsPerSession", 30), debugTrace));
// Utan cookies, så att ingen inloggning mot Min Golf kan följa med till en annan användares anrop.
builder.Services.AddHttpClient<MinGolfClient>()
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { UseCookies = false });
// Webben på golf.vilford.com. Under utveckling även localhost och index.html öppnad som fil (origin "null").
var isDevelopment = builder.Environment.IsDevelopment();
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p
    .SetIsOriginAllowed(origin => origin == "https://golf.vilford.com" ||
                                  (isDevelopment && (origin == "null" ||
                                      (Uri.TryCreate(origin, UriKind.Absolute, out var uri) && uri.IsLoopback))))
    .AllowAnyHeader()
    .AllowAnyMethod()));

var app = builder.Build();
await RoundStore.EnsureCreatedAsync(app.Services.GetRequiredService<CosmosClient>());

// Oväntade fel: ett kort meddelande till webben. Detaljer bara när felsökning är på.
app.UseExceptionHandler(error => error.Run(ctx =>
{
    var ex = ctx.Features.Get<IExceptionHandlerFeature>()?.Error;
    var message = debugTrace && ex != null ? ex.Message : "Något gick fel. Försök igen om en stund.";
    return Results.Json(new { message }, statusCode: 500).ExecuteAsync(ctx);
}));
if (!app.Environment.IsDevelopment()) app.UseHsts();
app.UseHttpsRedirection();
app.UseCors();
app.MapGolfApi();
await app.RunAsync();

/// <summary>Kopplar telemetri i Application Insights till den inloggade spelaren (golf-id).</summary>
internal class AuthenticatedUserInitializer(IHttpContextAccessor accessor) : ITelemetryInitializer
{
    public void Initialize(ITelemetry telemetry)
    {
        if (accessor.HttpContext?.User.Identity is { IsAuthenticated: true, Name: { } name })
            telemetry.Context.User.AuthenticatedUserId = name;
    }
}
