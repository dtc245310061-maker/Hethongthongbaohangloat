namespace Notification.Persistence.Domain;

public sealed class Campaign
{
    public Guid Id { get; set; }

    public required string Name { get; set; }

    public required string Subject { get; set; }

    public required string Body { get; set; }

    public CampaignStatus Status { get; set; } = CampaignStatus.Draft;

    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset? StartedAtUtc { get; set; }

    public DateTimeOffset? CompletedAtUtc { get; set; }

    public List<Delivery> Deliveries { get; set; } = [];

    public bool TryStart(DateTimeOffset startedAtUtc)
    {
        if (Status != CampaignStatus.Draft || Deliveries.Count == 0)
        {
            return false;
        }

        Status = CampaignStatus.Running;
        StartedAtUtc = startedAtUtc;
        return true;
    }
}
