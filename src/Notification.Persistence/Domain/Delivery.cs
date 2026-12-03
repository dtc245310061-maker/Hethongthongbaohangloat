namespace Notification.Persistence.Domain;

public sealed class Delivery
{
    public const int MaximumAttempts = 3;

    public Guid Id { get; set; }

    public Guid CampaignId { get; set; }

    public Campaign Campaign { get; set; } = null!;

    public required string RecipientEmail { get; set; }

    public string? RecipientName { get; set; }

    public DeliveryStatus Status { get; set; } = DeliveryStatus.Pending;

    public int AttemptCount { get; set; }

    public string? LastError { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset? SentAtUtc { get; set; }

    public List<DeliveryAttempt> Attempts { get; set; } = [];
}
