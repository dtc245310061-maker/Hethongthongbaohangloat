using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Admin.Web.Models;

namespace Admin.Web.Services;

public sealed class CampaignApiClient(HttpClient httpClient)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public Task<CampaignListResponse> GetCampaignsAsync(int skip, int take, CancellationToken cancellationToken) =>
        SendAsync<CampaignListResponse>(
            new HttpRequestMessage(HttpMethod.Get, $"/campaigns?skip={skip}&take={take}"),
            cancellationToken);

    public Task<CampaignDetailsResponse> GetCampaignAsync(Guid id, CancellationToken cancellationToken) =>
        SendAsync<CampaignDetailsResponse>(
            new HttpRequestMessage(HttpMethod.Get, $"/campaigns/{id}"),
            cancellationToken);

    public Task<CampaignCreatedResponse> CreateCampaignAsync(
        CampaignWriteRequest campaign,
        CancellationToken cancellationToken) =>
        SendAsync<CampaignCreatedResponse>(
            CreateJsonRequest(HttpMethod.Post, "/campaigns", campaign),
            cancellationToken);

    public Task<CampaignDetailsResponse> UpdateCampaignAsync(
        Guid id,
        CampaignWriteRequest campaign,
        CancellationToken cancellationToken) =>
        SendAsync<CampaignDetailsResponse>(
            CreateJsonRequest(HttpMethod.Put, $"/campaigns/{id}", campaign),
            cancellationToken);

    public Task<CampaignOperationResponse> StartCampaignAsync(Guid id, CancellationToken cancellationToken) =>
        SendAsync<CampaignOperationResponse>(
            new HttpRequestMessage(HttpMethod.Post, $"/campaigns/{id}/start"),
            cancellationToken);

    public Task<CampaignOperationResponse> RetryCampaignAsync(Guid id, CancellationToken cancellationToken) =>
        SendAsync<CampaignOperationResponse>(
            new HttpRequestMessage(HttpMethod.Post, $"/campaigns/{id}/retry"),
            cancellationToken);

    public Task<IReadOnlyList<DeliveryResponse>> GetDeliveriesAsync(
        Guid campaignId,
        string? status,
        int skip,
        int take,
        CancellationToken cancellationToken)
    {
        var query = $"?skip={skip}&take={take}";
        if (!string.IsNullOrWhiteSpace(status))
        {
            query += $"&status={Uri.EscapeDataString(status)}";
        }

        return SendAsync<IReadOnlyList<DeliveryResponse>>(
            new HttpRequestMessage(HttpMethod.Get, $"/campaigns/{campaignId}/deliveries{query}"),
            cancellationToken);
    }

    public Task<IReadOnlyList<DeliveryAttemptResponse>> GetDeliveryAttemptsAsync(
        Guid campaignId,
        Guid deliveryId,
        CancellationToken cancellationToken) =>
        SendAsync<IReadOnlyList<DeliveryAttemptResponse>>(
            new HttpRequestMessage(
                HttpMethod.Get,
                $"/campaigns/{campaignId}/deliveries/{deliveryId}/attempts"),
            cancellationToken);

    private static HttpRequestMessage CreateJsonRequest<TRequest>(
        HttpMethod method,
        string requestUri,
        TRequest content) =>
        new(method, requestUri)
        {
            Content = JsonContent.Create(content, options: JsonOptions)
        };

    private async Task<TResponse> SendAsync<TResponse>(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        using (request)
        using (var response = await httpClient.SendAsync(request, cancellationToken))
        {
            var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                throw new CampaignApiException(response.StatusCode, GetErrorMessage(response.StatusCode, responseBody));
            }

            try
            {
                return JsonSerializer.Deserialize<TResponse>(responseBody, JsonOptions)
                    ?? throw new CampaignApiException(
                        response.StatusCode,
                        "Campaign API returned an empty response.");
            }
            catch (JsonException exception)
            {
                throw new CampaignApiException(
                    response.StatusCode,
                    "Campaign API returned a response in an unexpected format.",
                    exception);
            }
        }
    }

    private static string GetErrorMessage(HttpStatusCode statusCode, string responseBody)
    {
        if (!string.IsNullOrWhiteSpace(responseBody))
        {
            try
            {
                var error = JsonSerializer.Deserialize<ApiErrorResponse>(responseBody, JsonOptions);
                var message = error?.Error ?? error?.Detail ?? error?.Title;
                if (!string.IsNullOrWhiteSpace(message))
                {
                    return message;
                }
            }
            catch (JsonException)
            {
            }

            return responseBody.Length <= 1000 ? responseBody : responseBody[..1000];
        }

        return $"Campaign API returned HTTP {(int)statusCode} ({statusCode}).";
    }

    private sealed record ApiErrorResponse(string? Error, string? Detail, string? Title);
}
