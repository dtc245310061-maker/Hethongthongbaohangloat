extern alias AdminWeb;

using System.Net;
using System.Text.Json;
using AdminModels = AdminWeb::Admin.Web.Models;
using AdminServices = AdminWeb::Admin.Web.Services;

namespace NotificationSystem.Tests;

public sealed class CampaignApiClientTests
{
    [Fact]
    public async Task CreateCampaignAsync_posts_the_campaign_api_contract()
    {
        string? requestBody = null;
        var handler = new StubHttpMessageHandler(async (request, cancellationToken) =>
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("/campaigns", request.RequestUri?.AbsolutePath);
            requestBody = await request.Content!.ReadAsStringAsync(cancellationToken);
            return JsonResponse(
                HttpStatusCode.Created,
                """{"id":"a55d9600-27a7-45d7-bb7c-f5a8b7aa1ee1","name":"Thông báo","status":"Draft","recipientCount":1,"createdAtUtc":"2026-12-03T00:00:00+00:00"}""");
        });
        var api = CreateClient(handler);

        var created = await api.CreateCampaignAsync(
            new AdminModels.CampaignWriteRequest(
                "Thông báo",
                "Tiêu đề",
                "Nội dung",
                [new AdminModels.CreateRecipientRequest("an@example.com", "An")]),
            CancellationToken.None);

        Assert.Equal("Draft", created.Status);
        using var requestJson = JsonDocument.Parse(requestBody!);
        Assert.Equal("Thông báo", requestJson.RootElement.GetProperty("name").GetString());
        var recipient = Assert.Single(requestJson.RootElement.GetProperty("recipients").EnumerateArray());
        Assert.Equal("an@example.com", recipient.GetProperty("email").GetString());
        Assert.Equal("An", recipient.GetProperty("name").GetString());
    }

    [Fact]
    public async Task GetDeliveriesAsync_sends_status_filter_and_deserializes_delivery_fields()
    {
        var handler = new StubHttpMessageHandler((request, _) =>
        {
            Assert.Equal("/campaigns/3f8f2f25-69f9-48e1-a17c-118cf449e731/deliveries", request.RequestUri?.AbsolutePath);
            Assert.Contains("status=Failed", request.RequestUri?.Query);
            return Task.FromResult(JsonResponse(
                HttpStatusCode.OK,
                """[{"id":"a55d9600-27a7-45d7-bb7c-f5a8b7aa1ee1","recipientEmail":"an@example.com","recipientName":"An","status":"Failed","attemptCount":2,"lastError":"timeout","createdAtUtc":"2026-12-03T00:00:00+00:00","updatedAtUtc":"2026-12-03T00:00:00+00:00","sentAtUtc":null}]"""));
        });
        var api = CreateClient(handler);

        var delivery = Assert.Single(await api.GetDeliveriesAsync(
            Guid.Parse("3f8f2f25-69f9-48e1-a17c-118cf449e731"),
            "Failed",
            0,
            50,
            CancellationToken.None));

        Assert.Equal("Failed", delivery.Status);
        Assert.Equal(2, delivery.AttemptCount);
        Assert.Equal("timeout", delivery.LastError);
    }

    [Fact]
    public async Task Api_error_response_is_reported_with_its_status_and_message()
    {
        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(JsonResponse(HttpStatusCode.Conflict, """{"error":"Only draft campaigns can be edited."}""")));
        var api = CreateClient(handler);

        var exception = await Assert.ThrowsAsync<AdminServices.CampaignApiException>(
            () => api.GetCampaignAsync(Guid.NewGuid(), CancellationToken.None));

        Assert.Equal(HttpStatusCode.Conflict, exception.StatusCode);
        Assert.Equal("Only draft campaigns can be edited.", exception.Message);
    }

    private static AdminServices.CampaignApiClient CreateClient(HttpMessageHandler handler)
    {
        var httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri("http://campaign-api.test")
        };
        return new AdminServices.CampaignApiClient(httpClient);
    }

    private static HttpResponseMessage JsonResponse(HttpStatusCode statusCode, string body) =>
        new(statusCode)
        {
            Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json")
        };

    private sealed class StubHttpMessageHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> sendAsync) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            sendAsync(request, cancellationToken);
    }
}
