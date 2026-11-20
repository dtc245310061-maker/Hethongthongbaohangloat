using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Notification.Contracts;
using Notification.Persistence;
using Notification.Persistence.Domain;
using Npgsql;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using RabbitMQ.Client.Exceptions;

namespace Notification.Worker;

public sealed class DeliveryConsumerService(
    IOptions<RabbitMqOptions> options,
    IServiceScopeFactory scopeFactory,
    SimulatedNotificationSender sender,
    ILogger<DeliveryConsumerService> logger) : BackgroundService
{
    private static readonly TimeSpan ProcessingLease = TimeSpan.FromMinutes(5);
    private readonly RabbitMqOptions _options = options.Value;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ConsumeUntilDisconnectedAsync(stoppingToken);
            }
            catch (Exception exception) when (
                exception is RabbitMQClientException or IOException or TimeoutException)
            {
                logger.LogWarning(exception, "Worker could not connect to RabbitMQ; retrying.");
            }

            if (!stoppingToken.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
            }
        }
    }

    private async Task ConsumeUntilDisconnectedAsync(CancellationToken cancellationToken)
    {
        var factory = new ConnectionFactory
        {
            HostName = _options.HostName,
            Port = _options.Port,
            UserName = _options.UserName,
            Password = _options.Password,
            AutomaticRecoveryEnabled = false,
            ConsumerDispatchConcurrency = 1,
            ClientProvidedName = $"notification-worker:{Environment.MachineName}"
        };

        await using var connection = await factory.CreateConnectionAsync(cancellationToken);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: cancellationToken);
        await channel.QueueDeclareAsync(
            queue: _options.QueueName,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: null,
            cancellationToken: cancellationToken);
        await channel.BasicQosAsync(prefetchSize: 0, prefetchCount: 1, global: false, cancellationToken);

        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += async (_, eventArgs) =>
        {
            DeliveryProcessingResult result;
            try
            {
                result = await ProcessMessageAsync(eventArgs, cancellationToken);
            }
            catch (Exception exception) when (exception is NpgsqlException or DbUpdateException)
            {
                logger.LogError(exception, "Database operation failed while processing delivery tag {DeliveryTag}.", eventArgs.DeliveryTag);
                result = DeliveryProcessingResult.Retry;
            }

            switch (result)
            {
                case DeliveryProcessingResult.Acknowledged:
                    await channel.BasicAckAsync(eventArgs.DeliveryTag, multiple: false, cancellationToken);
                    break;
                case DeliveryProcessingResult.Retry:
                    await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
                    await channel.BasicNackAsync(eventArgs.DeliveryTag, multiple: false, requeue: true, cancellationToken);
                    break;
                case DeliveryProcessingResult.Rejected:
                    await channel.BasicNackAsync(eventArgs.DeliveryTag, multiple: false, requeue: false, cancellationToken);
                    break;
                default:
                    throw new InvalidOperationException($"Unknown delivery processing result: {result}.");
            }
        };

        await channel.BasicConsumeAsync(
            queue: _options.QueueName,
            autoAck: false,
            consumer: consumer,
            cancellationToken: cancellationToken);
        logger.LogInformation("Worker is consuming queue {QueueName}.", _options.QueueName);

        while (!cancellationToken.IsCancellationRequested && connection.IsOpen && channel.IsOpen)
        {
            await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
        }

        logger.LogWarning("RabbitMQ connection closed; worker will reconnect.");
    }

    private async Task<DeliveryProcessingResult> ProcessMessageAsync(
        BasicDeliverEventArgs eventArgs,
        CancellationToken cancellationToken)
    {
        DeliveryJob? job;
        try
        {
            job = JsonSerializer.Deserialize<DeliveryJob>(eventArgs.Body.Span);
        }
        catch (JsonException exception)
        {
            logger.LogError(exception, "Rejecting malformed job with delivery tag {DeliveryTag}.", eventArgs.DeliveryTag);
            return DeliveryProcessingResult.Rejected;
        }

        if (job is null || job.DeliveryId == Guid.Empty || job.CampaignId == Guid.Empty)
        {
            logger.LogError("Rejecting invalid job with delivery tag {DeliveryTag}.", eventArgs.DeliveryTag);
            return DeliveryProcessingResult.Rejected;
        }

        await using var scope = scopeFactory.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<NotificationDbContext>();
        var now = DateTimeOffset.UtcNow;
        var leaseExpiredBefore = now - ProcessingLease;
        var claimedCount = await database.Deliveries
            .Where(delivery =>
                delivery.Id == job.DeliveryId
                && delivery.CampaignId == job.CampaignId
                && (delivery.Status == DeliveryStatus.Pending
                    || (delivery.Status == DeliveryStatus.Processing && delivery.UpdatedAtUtc < leaseExpiredBefore)))
            .ExecuteUpdateAsync(update => update
                .SetProperty(delivery => delivery.Status, DeliveryStatus.Processing)
                .SetProperty(delivery => delivery.AttemptCount, delivery => delivery.AttemptCount + 1)
                .SetProperty(delivery => delivery.UpdatedAtUtc, now), cancellationToken);

        if (claimedCount == 0)
        {
            var current = await database.Deliveries
                .AsNoTracking()
                .Where(delivery => delivery.Id == job.DeliveryId && delivery.CampaignId == job.CampaignId)
                .Select(delivery => new { delivery.Status, delivery.UpdatedAtUtc })
                .SingleOrDefaultAsync(cancellationToken);

            if (current is null)
            {
                logger.LogError("Rejecting job for unknown delivery {DeliveryId}.", job.DeliveryId);
                return DeliveryProcessingResult.Rejected;
            }

            if (current.Status is DeliveryStatus.Sent or DeliveryStatus.Failed)
            {
                logger.LogInformation("Acknowledging duplicate job for terminal delivery {DeliveryId}.", job.DeliveryId);
                return DeliveryProcessingResult.Acknowledged;
            }

            logger.LogInformation("Delivery {DeliveryId} is already being processed; retrying the duplicate job later.", job.DeliveryId);
            return DeliveryProcessingResult.Retry;
        }

        var delivery = await database.Deliveries
            .Include(item => item.Campaign)
            .SingleAsync(item => item.Id == job.DeliveryId, cancellationToken);

        try
        {
            await sender.SendAsync(delivery, cancellationToken);
            delivery.Status = DeliveryStatus.Sent;
            delivery.LastError = null;
            delivery.SentAtUtc = DateTimeOffset.UtcNow;
        }
        catch (NotificationDeliveryException exception)
        {
            delivery.Status = DeliveryStatus.Failed;
            delivery.LastError = exception.Message;
            logger.LogWarning(
                exception,
                "Notification delivery failed for {DeliveryId}; it can be retried from the API.",
                delivery.Id);
        }

        delivery.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await database.SaveChangesAsync(cancellationToken);
        await CompleteCampaignIfFinishedAsync(database, delivery.CampaignId, cancellationToken);
        return DeliveryProcessingResult.Acknowledged;
    }

    private static async Task CompleteCampaignIfFinishedAsync(
        NotificationDbContext database,
        Guid campaignId,
        CancellationToken cancellationToken)
    {
        var hasUnfinishedDeliveries = await database.Deliveries.AnyAsync(
            delivery => delivery.CampaignId == campaignId
                && delivery.Status != DeliveryStatus.Sent
                && delivery.Status != DeliveryStatus.Failed,
            cancellationToken);

        if (!hasUnfinishedDeliveries)
        {
            var completedAtUtc = DateTimeOffset.UtcNow;
            await database.Campaigns
                .Where(campaign => campaign.Id == campaignId && campaign.Status == CampaignStatus.Running)
                .ExecuteUpdateAsync(update => update
                    .SetProperty(campaign => campaign.Status, CampaignStatus.Completed)
                    .SetProperty(campaign => campaign.CompletedAtUtc, completedAtUtc), cancellationToken);
        }
    }
}
