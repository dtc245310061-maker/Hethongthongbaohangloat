using Campaign.Api.Services;
using Notification.Persistence.Domain;

namespace NotificationSystem.Tests;

public sealed class CampaignDeliveryStatisticsTests
{
    [Fact]
    public void FromStatuses_CountsEveryDeliveryStateSeparately()
    {
        var statistics = CampaignDeliveryStatistics.FromStatuses(
        [
            DeliveryStatus.Pending,
            DeliveryStatus.Pending,
            DeliveryStatus.Processing,
            DeliveryStatus.Sent,
            DeliveryStatus.Sent,
            DeliveryStatus.Sent,
            DeliveryStatus.Failed
        ]);

        Assert.Equal(new CampaignDeliveryStatistics(2, 1, 3, 1), statistics);
    }

    [Fact]
    public void FromStatuses_ReturnsZeroCountsForAnEmptyCampaign()
    {
        var statistics = CampaignDeliveryStatistics.FromStatuses([]);

        Assert.Equal(new CampaignDeliveryStatistics(0, 0, 0, 0), statistics);
    }
}
