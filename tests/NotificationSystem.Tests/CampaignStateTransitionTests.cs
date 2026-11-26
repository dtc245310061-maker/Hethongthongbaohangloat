using Notification.Persistence.Domain;
using CampaignEntity = Notification.Persistence.Domain.Campaign;

namespace NotificationSystem.Tests;

public sealed class CampaignStateTransitionTests
{
    [Fact]
    public void TryStart_TransitionsDraftCampaignToRunning()
    {
        var campaign = CreateCampaignWithRecipient();
        var startedAtUtc = DateTimeOffset.UtcNow;

        var started = campaign.TryStart(startedAtUtc);

        Assert.True(started);
        Assert.Equal(CampaignStatus.Running, campaign.Status);
        Assert.Equal(startedAtUtc, campaign.StartedAtUtc);
        Assert.Null(campaign.CompletedAtUtc);
    }

    [Fact]
    public void TryStart_RejectsCampaignThatIsNotDraftOrHasNoRecipients()
    {
        var runningCampaign = CreateCampaignWithRecipient();
        runningCampaign.Status = CampaignStatus.Running;
        var emptyCampaign = new CampaignEntity { Name = "Empty", Subject = "Subject", Body = "Body" };

        Assert.False(runningCampaign.TryStart(DateTimeOffset.UtcNow));
        Assert.False(emptyCampaign.TryStart(DateTimeOffset.UtcNow));
        Assert.Equal(CampaignStatus.Running, runningCampaign.Status);
        Assert.Equal(CampaignStatus.Draft, emptyCampaign.Status);
    }

    private static CampaignEntity CreateCampaignWithRecipient()
    {
        var campaignId = Guid.NewGuid();
        return new CampaignEntity
        {
            Id = campaignId,
            Name = "Campaign",
            Subject = "Subject",
            Body = "Body",
            Deliveries =
            [
                new Delivery
                {
                    Id = Guid.NewGuid(),
                    CampaignId = campaignId,
                    RecipientEmail = "user@example.com"
                }
            ]
        };
    }
}
