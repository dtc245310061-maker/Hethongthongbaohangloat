using System.Text.Json.Serialization;
using Campaign.Api.Endpoints;
using Campaign.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Notification.Contracts;
using Notification.Persistence;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

var connectionString = builder.Configuration.GetConnectionString("Postgres")
    ?? throw new InvalidOperationException("ConnectionStrings:Postgres must be configured.");
builder.Services.AddDbContext<NotificationDbContext>(options => options.UseNpgsql(connectionString));
builder.Services.AddOptions<RabbitMqOptions>()
    .Bind(builder.Configuration.GetSection(RabbitMqOptions.SectionName))
    .Validate(options => !string.IsNullOrWhiteSpace(options.HostName), "RabbitMq:HostName is required.")
    .Validate(options => options.Port is > 0 and <= 65535, "RabbitMq:Port must be a valid TCP port.")
    .Validate(options => !string.IsNullOrWhiteSpace(options.UserName), "RabbitMq:UserName is required.")
    .Validate(options => !string.IsNullOrWhiteSpace(options.Password), "RabbitMq:Password is required.")
    .Validate(options => !string.IsNullOrWhiteSpace(options.QueueName), "RabbitMq:QueueName is required.")
    .ValidateOnStart();
builder.Services.AddHostedService<OutboxPublisherService>();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.UseSwagger();
    app.UseSwaggerUI();
    app.UseStaticFiles();
}

app.MapGet("/health", async (NotificationDbContext database, CancellationToken cancellationToken) =>
{
    var canConnect = await database.Database.CanConnectAsync(cancellationToken);
    return canConnect
        ? Results.Ok(new { status = "healthy" })
        : Results.Problem("Database is unavailable.", statusCode: StatusCodes.Status503ServiceUnavailable);
});

app.MapGroup("/campaigns").MapCampaignEndpoints();

await InitializeDatabaseAsync(app);
app.Run();

static async Task InitializeDatabaseAsync(WebApplication app)
{
    const int maximumAttempts = 30;
    var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("DatabaseStartup");

    for (var attempt = 1; ; attempt++)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<NotificationDbContext>();
        try
        {
            await DatabaseMigrationInitializer.InitializeAsync(database, CancellationToken.None);
            logger.LogInformation("Database schema is ready.");
            return;
        }
        catch (NpgsqlException exception) when (attempt < maximumAttempts)
        {
            logger.LogWarning(
                exception,
                "Database is not ready (attempt {Attempt}/{MaximumAttempts}); retrying shortly.",
                attempt,
                maximumAttempts);
            await Task.Delay(TimeSpan.FromSeconds(2));
        }
    }
}

public partial class Program { }
