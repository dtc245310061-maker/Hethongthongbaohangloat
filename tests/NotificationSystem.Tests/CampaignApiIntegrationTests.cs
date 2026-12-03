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
    public async Task UpdateCampaign_ReplacesDraftRecipientsAndRejectsUpdatesAfterStart()
    {
        var createResponse = await _client.PostAsJsonAsync(
            "/campaigns",
            new CreateCampaignRequest(
                "Draft campaign",
                "Old subject",
                "Old body",
                [new CreateRecipientRequest("old@example.com", "Old")]));
        var created = await createResponse.Content.ReadFromJsonAsync<CreatedCampaignResponse>();
        Assert.NotNull(created);

        var updateResponse = await _client.PutAsJsonAsync(
            $"/campaigns/{created.Id}",
            new UpdateCampaignRequest(
                "Updated campaign",
                "New subject",
                "New body",
                [
                    new CreateRecipientRequest("new@example.com", "New"),
                    new CreateRecipientRequest("second@example.com", "Second")
                ]));

        Assert.True(
            updateResponse.StatusCode == HttpStatusCode.OK,
            $"Expected 200 OK but received {(int)updateResponse.StatusCode}: {await updateResponse.Content.ReadAsStringAsync()}");
        var deliveries = await _client.GetFromJsonAsync<DeliveryResponse[]>(
            $"/campaigns/{created.Id}/deliveries",
            JsonOptions);
        Assert.NotNull(deliveries);
        Assert.Equal(2, deliveries.Length);
        Assert.Contains(deliveries, item => item.RecipientEmail == "new@example.com");

        var recipientRemovalResponse = await _client.PutAsJsonAsync(
            $"/campaigns/{created.Id}",
            new UpdateCampaignRequest(
                "Updated campaign",
                "New subject",
                "New body",
                [new CreateRecipientRequest("new@example.com", "New")]));
        Assert.Equal(HttpStatusCode.OK, recipientRemovalResponse.StatusCode);

        deliveries = await _client.GetFromJsonAsync<DeliveryResponse[]>(
            $"/campaigns/{created.Id}/deliveries",
            JsonOptions);
        Assert.NotNull(deliveries);
        Assert.Equal("new@example.com", Assert.Single(deliveries).RecipientEmail);

        var startResponse = await _client.PostAsync($"/campaigns/{created.Id}/start", content: null);
        Assert.Equal(HttpStatusCode.Accepted, startResponse.StatusCode);

        var lateUpdateResponse = await _client.PutAsJsonAsync(
            $"/campaigns/{created.Id}",
            new UpdateCampaignRequest("Not allowed", "Subject", "Body", [new("late@example.com", null)]));

        Assert.Equal(HttpStatusCode.Conflict, lateUpdateResponse.StatusCode);
        var details = await _client.GetFromJsonAsync<CampaignDetailsResponse>(
            $"/campaigns/{created.Id}",
            JsonOptions);
        Assert.NotNull(details);
        Assert.Equal("Updated campaign", details.Name);
        Assert.Equal("New body", details.Body);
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
                    },
                    new Delivery
                    {
                        Id = Guid.NewGuid(),
                        CampaignId = campaignId,
                        RecipientEmail = "sent@example.com",
                        Status = DeliveryStatus.Sent,
                        SentAtUtc = DateTimeOffset.UtcNow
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

        var deliveries = await _client.GetFromJsonAsync<DeliveryResponse[]>(
            $"/campaigns/{campaignId}/deliveries",
            JsonOptions);
        Assert.NotNull(deliveries);
        Assert.Equal(DeliveryStatus.Pending, Assert.Single(deliveries, item => item.RecipientEmail == "failed@example.com").Status);
        Assert.Equal("Provider unavailable", Assert.Single(deliveries, item => item.RecipientEmail == "failed@example.com").LastError);
        Assert.Equal(DeliveryStatus.Sent, Assert.Single(deliveries, item => item.RecipientEmail == "sent@example.com").Status);

        using var verificationScope = factory.Services.CreateScope();
        var verificationDatabase = verificationScope.ServiceProvider.GetRequiredService<NotificationDbContext>();
        Assert.Equal(1, await verificationDatabase.OutboxMessages.CountAsync(message => message.CampaignId == campaignId));
    }

    [Fact]
    public async Task RetryCampaign_RejectsDeliveriesThatReachedMaximumAttempts()
    {
        var campaignId = Guid.NewGuid();
        using (var scope = factory.Services.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<NotificationDbContext>();
            database.Campaigns.Add(new CampaignEntity
            {
                Id = campaignId,
                Name = "Exhausted campaign",
                Subject = "Subject",
                Body = "Body",
                Status = CampaignStatus.Completed,
                Deliveries =
                [
                    new Delivery
                    {
                        Id = Guid.NewGuid(),
                        CampaignId = campaignId,
                        RecipientEmail = "exhausted@example.com",
                        Status = DeliveryStatus.Failed,
                        AttemptCount = Delivery.MaximumAttempts,
                        LastError = "Still failing"
                    }
                ]
            });
            await database.SaveChangesAsync();
        }

        var response = await _client.PostAsync($"/campaigns/{campaignId}/retry", content: null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        using var verificationScope = factory.Services.CreateScope();
        var verificationDatabase = verificationScope.ServiceProvider.GetRequiredService<NotificationDbContext>();
        var delivery = await verificationDatabase.Deliveries.SingleAsync(item => item.CampaignId == campaignId);
        Assert.Equal(DeliveryStatus.Failed, delivery.Status);
        Assert.Equal(Delivery.MaximumAttempts, delivery.AttemptCount);
        Assert.Equal(0, await verificationDatabase.OutboxMessages.CountAsync(message => message.CampaignId == campaignId));
    }

    [Fact]
    public async Task ListDeliveryAttempts_ReturnsHistoryInAttemptOrder()
    {
        var campaignId = Guid.NewGuid();
        var deliveryId = Guid.NewGuid();
        using (var scope = factory.Services.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<NotificationDbContext>();
            database.Campaigns.Add(new CampaignEntity
            {
                Id = campaignId,
                Name = "Attempt history",
                Subject = "Subject",
                Body = "Body",
                Deliveries =
                [
                    new Delivery
                    {
                        Id = deliveryId,
                        CampaignId = campaignId,
                        RecipientEmail = "history@example.com",
                        Status = DeliveryStatus.Sent,
                        AttemptCount = 2,
                        Attempts =
                        [
                            new DeliveryAttempt
                            {
                                Id = Guid.NewGuid(),
                                AttemptNumber = 2,
                                Status = DeliveryAttemptStatus.Sent,
                                StartedAtUtc = DateTimeOffset.UtcNow.AddMinutes(1),
                                CompletedAtUtc = DateTimeOffset.UtcNow.AddMinutes(1)
                            },
                            new DeliveryAttempt
                            {
                                Id = Guid.NewGuid(),
                                AttemptNumber = 1,
                                Status = DeliveryAttemptStatus.Failed,
                                Error = "Provider unavailable",
                                StartedAtUtc = DateTimeOffset.UtcNow,
                                CompletedAtUtc = DateTimeOffset.UtcNow
                            }
                        ]
                    }
                ]
            });
            await database.SaveChangesAsync();
        }

        var attempts = await _client.GetFromJsonAsync<DeliveryAttemptResponse[]>(
            $"/campaigns/{campaignId}/deliveries/{deliveryId}/attempts",
            JsonOptions);

        Assert.NotNull(attempts);
        Assert.Equal(2, attempts.Length);
        Assert.Equal(1, attempts[0].AttemptNumber);
        Assert.Equal(DeliveryAttemptStatus.Failed, attempts[0].Status);
        Assert.Equal("Provider unavailable", attempts[0].Error);
        Assert.Equal(2, attempts[1].AttemptNumber);
        Assert.Equal(DeliveryAttemptStatus.Sent, attempts[1].Status);
    }

    [Fact]
    public async Task CreateCampaign_RejectsNullRequestBody()
    {
        using var content = new StringContent("null", System.Text.Encoding.UTF8, "application/json");

        var response = await _client.PostAsync("/campaigns", content);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task ApiDocumentation_ExposesOpenApiDocumentAndSwaggerUi()
    {
        using var openApiResponse = await _client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, openApiResponse.StatusCode);
        var openApi = await openApiResponse.Content.ReadAsStringAsync();
        Assert.Contains("UpdateDraftCampaign", openApi);
        Assert.Contains("ListDeliveryAttempts", openApi);

        using var swaggerResponse = await _client.GetAsync("/swagger/index.html");
        Assert.Equal(HttpStatusCode.OK, swaggerResponse.StatusCode);
        var swaggerHtml = await swaggerResponse.Content.ReadAsStringAsync();
        Assert.Contains("swagger-ui-bundle.js", swaggerHtml);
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
