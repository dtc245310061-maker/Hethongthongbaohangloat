using System.ComponentModel.DataAnnotations;
using System.Diagnostics.CodeAnalysis;
using Campaign.Api.Contracts;

namespace Campaign.Api.Services;

public static class CampaignRequestValidator
{
    private const int MaximumRecipients = 10_000;

    public static bool TryValidate(
        UpdateCampaignRequest? request,
        [NotNullWhen(true)] out ValidatedCampaignRequest? validatedRequest,
        out string? error) =>
        TryValidate(
            request is null
                ? null
                : new CreateCampaignRequest(request.Name, request.Subject, request.Body, request.Recipients),
            out validatedRequest,
            out error);

    public static bool TryValidate(
        CreateCampaignRequest? request,
        [NotNullWhen(true)] out ValidatedCampaignRequest? validatedRequest,
        out string? error)
    {
        validatedRequest = null;
        error = null;

        if (request is null)
        {
            error = "A campaign request is required.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > 200)
        {
            error = "Name is required and must be at most 200 characters.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(request.Subject) || request.Subject.Trim().Length > 300)
        {
            error = "Subject is required and must be at most 300 characters.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(request.Body) || request.Body.Length > 20_000)
        {
            error = "Body is required and must be at most 20000 characters.";
            return false;
        }

        if (request.Recipients is null || request.Recipients.Count is 0 or > MaximumRecipients)
        {
            error = $"Provide between 1 and {MaximumRecipients} recipients.";
            return false;
        }

        var emailValidator = new EmailAddressAttribute();
        var recipients = new List<ValidatedCampaignRecipient>();
        foreach (var recipient in request.Recipients)
        {
            var email = recipient?.Email?.Trim();
            var name = recipient?.Name?.Trim();
            if (string.IsNullOrWhiteSpace(email)
                || email.Length > 320
                || !emailValidator.IsValid(email)
                || name?.Length > 200)
            {
                error = "Each recipient must have a valid email and a name up to 200 characters.";
                return false;
            }

            recipients.Add(new ValidatedCampaignRecipient(email, string.IsNullOrEmpty(name) ? null : name));
        }

        validatedRequest = new ValidatedCampaignRequest(
            request.Name.Trim(),
            request.Subject.Trim(),
            request.Body,
            recipients
                .DistinctBy(recipient => recipient.Email, StringComparer.OrdinalIgnoreCase)
                .ToList());
        return true;
    }
}

public sealed record ValidatedCampaignRequest(
    string Name,
    string Subject,
    string Body,
    IReadOnlyList<ValidatedCampaignRecipient> Recipients);

public sealed record ValidatedCampaignRecipient(string Email, string? Name);
