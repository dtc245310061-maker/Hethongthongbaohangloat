namespace Notification.Persistence.Domain;

public sealed class DeliveryAttempt
{
    public Guid Id { get; set; }

    public Guid DeliveryId { get; set; }

    public Delivery Delivery { get; set; } = null!;

    public int AttemptNumber { get; set; }

    public DeliveryAttemptStatus Status { get; set; } = DeliveryAttemptStatus.Processing;

    public string? Error { get; set; }

    public DateTimeOffset StartedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset? CompletedAtUtc { get; set; }
}
