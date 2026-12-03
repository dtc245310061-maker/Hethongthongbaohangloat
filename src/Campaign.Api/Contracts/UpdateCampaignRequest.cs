namespace Campaign.Api.Contracts;

/// <summary>Replaces campaign content and recipient list while the campaign is a draft.</summary>
public sealed record UpdateCampaignRequest(
    string? Name,
    string? Subject,
    string? Body,
    IReadOnlyList<CreateRecipientRequest?>? Recipients);
