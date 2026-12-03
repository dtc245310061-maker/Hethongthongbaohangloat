using Notification.Persistence.Domain;

namespace Campaign.Api.Contracts;

public sealed record CampaignSummaryResponse(
    Guid Id,
    string Name,
    string Subject,
    CampaignStatus Status,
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
    CampaignStatus Status,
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
    DeliveryStatus Status,
    int AttemptCount,
    string? LastError,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc,
    DateTimeOffset? SentAtUtc);

/// <summary>Represents one send attempt for a delivery.</summary>
public sealed record DeliveryAttemptResponse(
    int AttemptNumber,
    DeliveryAttemptStatus Status,
    string? Error,
    DateTimeOffset StartedAtUtc,
    DateTimeOffset? CompletedAtUtc);
