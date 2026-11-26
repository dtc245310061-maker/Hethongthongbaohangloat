using Notification.Persistence.Domain;

namespace Campaign.Api.Services;

public sealed record CampaignDeliveryStatistics(
    int PendingCount,
    int ProcessingCount,
    int SentCount,
    int FailedCount)
{
    public static CampaignDeliveryStatistics FromStatuses(IEnumerable<DeliveryStatus> statuses)
    {
        ArgumentNullException.ThrowIfNull(statuses);

        var pendingCount = 0;
        var processingCount = 0;
        var sentCount = 0;
        var failedCount = 0;

        foreach (var status in statuses)
        {
            switch (status)
            {
                case DeliveryStatus.Pending:
                    pendingCount++;
                    break;
                case DeliveryStatus.Processing:
                    processingCount++;
                    break;
                case DeliveryStatus.Sent:
                    sentCount++;
                    break;
                case DeliveryStatus.Failed:
                    failedCount++;
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(statuses), status, "Unknown delivery status.");
            }
        }

        return new CampaignDeliveryStatistics(pendingCount, processingCount, sentCount, failedCount);
    }
}
