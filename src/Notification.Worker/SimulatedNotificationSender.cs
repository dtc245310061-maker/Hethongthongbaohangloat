using Notification.Persistence.Domain;

namespace Notification.Worker;

public sealed class SimulatedNotificationSender(ILogger<SimulatedNotificationSender> logger)
{
    public async Task SendAsync(Delivery delivery, CancellationToken cancellationToken)
    {
        await Task.Delay(TimeSpan.FromMilliseconds(150), cancellationToken);

        if (delivery.AttemptCount == 1
            && delivery.RecipientEmail.EndsWith(".invalid", StringComparison.OrdinalIgnoreCase))
        {
            throw new NotificationDeliveryException("The simulated notification provider rejected this reserved test domain.");
        }

        logger.LogInformation("Simulated notification sent for delivery {DeliveryId}.", delivery.Id);
    }
}

public sealed class NotificationDeliveryException(string message) : Exception(message);
