using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Campaign.Api.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Notification.Persistence;
using Notification.Persistence.Domain;
using CampaignEntity = Notification.Persistence.Domain.Campaign;

namespace NotificationSystem.Tests;

public sealed class CampaignApiIntegrationTests(CampaignApiFactory factory)
    : IClassFixture<CampaignApiFactory>
{
    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task CampaignEndpoints_CreateDeduplicatedDeliveriesAndStartCampaign()
    {
        var request = new CreateCampaignRequest(
            "Integration campaign",
            "Subject",
            "Body",
            [
                new CreateRecipientRequest("person@example.com", "Person"),
                new CreateRecipientRequest("PERSON@example.com", "Duplicate")
            ]);

        var createResponse = await _client.PostAsJsonAsync("/campaigns", request);

        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
        var created = await createResponse.Content.ReadFromJsonAsync<CreatedCampaignResponse>();
        Assert.NotNull(created);
        Assert.Equal(1, created.RecipientCount);

        var deliveries = await _client.GetFromJsonAsync<DeliveryResponse[]>(
            $"/campaigns/{created.Id}/deliveries",
            JsonOptions);
        Assert.NotNull(deliveries);
        Assert.Single(deliveries);
        Assert.Equal(DeliveryStatus.Pending, deliveries[0].Status);

        var startResponse = await _client.PostAsync($"/campaigns/{created.Id}/start", content: null);
        Assert.Equal(HttpStatusCode.Accepted, startResponse.StatusCode);
        var started = await startResponse.Content.ReadFromJsonAsync<StartedCampaignResponse>();
        Assert.NotNull(started);
        Assert.Equal(CampaignStatus.Running.ToString(), started.Status);
        Assert.Equal(1, started.QueuedJobCount);

        var duplicateStart = await _client.PostAsync($"/campaigns/{created.Id}/start", content: null);
        Assert.Equal(HttpStatusCode.Conflict, duplicateStart.StatusCode);

        var details = await _client.GetFromJsonAsync<CampaignDetailsResponse>(
            $"/campaigns/{created.Id}",
            JsonOptions);
        Assert.NotNull(details);
        Assert.Equal(CampaignStatus.Running, details.Status);
        Assert.Equal(1, details.PendingCount);
        Assert.Equal(0, details.ProcessingCount);
    }

    [Fact]
    public async Task GetCampaign_ReturnsSeparateCountsForAllDeliveryStates()
    {
        var campaignId = Guid.NewGuid();
        using (var scope = factory.Services.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<NotificationDbContext>();
            var campaign = new CampaignEntity
            {
                Id = campaignId,
                Name = "Statistics campaign",
                Subject = "Subject",
                Body = "Body",
                Status = CampaignStatus.Running,
                Deliveries = Enum.GetValues<DeliveryStatus>()
                    .Select(status => new Delivery
                    {
                        Id = Guid.NewGuid(),
                        CampaignId = campaignId,
                        RecipientEmail = $"{status.ToString().ToLowerInvariant()}@example.com",
                        Status = status
                    })
                    .ToList()
            };
            database.Campaigns.Add(campaign);
            await database.SaveChangesAsync();
        }

        var details = await _client.GetFromJsonAsync<CampaignDetailsResponse>(
            $"/campaigns/{campaignId}",
            JsonOptions);

        Assert.NotNull(details);
        Assert.Equal(1, details.PendingCount);
        Assert.Equal(1, details.ProcessingCount);
        Assert.Equal(1, details.SentCount);
        Assert.Equal(1, details.FailedCount);

        var campaignList = await _client.GetFromJsonAsync<CampaignListResponse>(
            "/campaigns?take=200",
            JsonOptions);
        Assert.NotNull(campaignList);
        var summary = Assert.Single(campaignList.Campaigns, item => item.Id == campaignId);
        Assert.Equal(1, summary.PendingCount);
        Assert.Equal(1, summary.ProcessingCount);
        Assert.Equal(1, summary.SentCount);
        Assert.Equal(1, summary.FailedCount);
    }

    [Fact]
    public async Task RetryCampaign_ResetsFailedDeliveriesAndQueuesThemAgain()
    {
        var campaignId = Guid.NewGuid();
        using (var scope = factory.Services.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<NotificationDbContext>();
            database.Campaigns.Add(new CampaignEntity
            {
                Id = campaignId,
                Name = "Retry campaign",
                Subject = "Subject",
                Body = "Body",
                Status = CampaignStatus.Completed,
                CompletedAtUtc = DateTimeOffset.UtcNow,
                Deliveries =
                [
                    new Delivery
                    {
                        Id = Guid.NewGuid(),
                        CampaignId = campaignId,
                        RecipientEmail = "failed@example.com",
                        Status = DeliveryStatus.Failed,
                        LastError = "Provider unavailable"
                    }
                ]
            });
            await database.SaveChangesAsync();
        }

        var retryResponse = await _client.PostAsync($"/campaigns/{campaignId}/retry", content: null);

        Assert.Equal(HttpStatusCode.Accepted, retryResponse.StatusCode);
        var details = await _client.GetFromJsonAsync<CampaignDetailsResponse>(
            $"/campaigns/{campaignId}",
            JsonOptions);
        Assert.NotNull(details);
        Assert.Equal(CampaignStatus.Running, details.Status);
        Assert.Equal(1, details.PendingCount);
        Assert.Equal(0, details.FailedCount);

        using var verificationScope = factory.Services.CreateScope();
        var verificationDatabase = verificationScope.ServiceProvider.GetRequiredService<NotificationDbContext>();
        Assert.Equal(1, await verificationDatabase.OutboxMessages.CountAsync(message => message.CampaignId == campaignId));
    }

    [Fact]
    public async Task CreateCampaign_RejectsNullRequestBody()
    {
        using var content = new StringContent("null", System.Text.Encoding.UTF8, "application/json");

        var response = await _client.PostAsync("/campaigns", content);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }

    private sealed record CreatedCampaignResponse(Guid Id, int RecipientCount);

    private sealed record StartedCampaignResponse(string Status, int QueuedJobCount);
}
