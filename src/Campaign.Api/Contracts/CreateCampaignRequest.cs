namespace Campaign.Api.Contracts;

public sealed record CreateCampaignRequest(
    string? Name,
    string? Subject,
    string? Body,
    IReadOnlyList<CreateRecipientRequest?>? Recipients);

public sealed record CreateRecipientRequest(string? Email, string? Name);
