namespace Notification.Persistence.Domain;

public sealed class OutboxMessage
{
    public Guid Id { get; set; }

    public Guid DeliveryId { get; set; }

    public Guid CampaignId { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset? PublishedAtUtc { get; set; }

    public int PublishAttemptCount { get; set; }
}
