namespace Admin.Web.Models;

public sealed record CampaignSummaryResponse(
    Guid Id,
    string Name,
    string Subject,
    string Status,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? StartedAtUtc,
    int PendingCount,
    int ProcessingCount,
    int SentCount,
    int FailedCount);

public sealed record CampaignDetailsResponse(
    Guid Id,
    string Name,
    string Subject,
    string Body,
    string Status,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? StartedAtUtc,
    int PendingCount,
    int ProcessingCount,
    int SentCount,
    int FailedCount);

public sealed record CampaignListResponse(
    IReadOnlyList<CampaignSummaryResponse> Campaigns,
    int Total,
    int Skip,
    int Take);

public sealed record DeliveryResponse(
    Guid Id,
    string RecipientEmail,
    string? RecipientName,
    string Status,
    int AttemptCount,
    string? LastError,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc,
    DateTimeOffset? SentAtUtc);

public sealed record DeliveryAttemptResponse(
    int AttemptNumber,
    string Status,
    string? Error,
    DateTimeOffset StartedAtUtc,
    DateTimeOffset? CompletedAtUtc);

public sealed record CreateRecipientRequest(string Email, string? Name);

public sealed record CampaignWriteRequest(
    string Name,
    string Subject,
    string Body,
    IReadOnlyList<CreateRecipientRequest> Recipients);

public sealed record CampaignCreatedResponse(
    Guid Id,
    string Name,
    string Status,
    int RecipientCount,
    DateTimeOffset CreatedAtUtc);

public sealed record CampaignOperationResponse(
    Guid Id,
    string Status,
    int? RecipientCount,
    int? QueuedJobCount,
    int? RetriedJobCount);
