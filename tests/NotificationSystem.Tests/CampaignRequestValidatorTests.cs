using Campaign.Api.Contracts;
using Campaign.Api.Services;

namespace NotificationSystem.Tests;

public sealed class CampaignRequestValidatorTests
{
    [Fact]
    public void TryValidate_TrimsFieldsAndDeduplicatesEmailsIgnoringCase()
    {
        var request = new CreateCampaignRequest(
            "  Notices  ",
            "  Update  ",
            "Message body",
            [
                new CreateRecipientRequest(" user@example.com ", " User "),
                new CreateRecipientRequest("USER@example.com", "Duplicate")
            ]);

        var isValid = CampaignRequestValidator.TryValidate(request, out var validated, out var error);

        Assert.True(isValid);
        Assert.Null(error);
        Assert.NotNull(validated);
        Assert.Equal("Notices", validated.Name);
        Assert.Equal("Update", validated.Subject);
        var recipient = Assert.Single(validated.Recipients);
        Assert.Equal("user@example.com", recipient.Email);
        Assert.Equal("User", recipient.Name);
    }

    [Theory]
    [MemberData(nameof(InvalidRequests))]
    public void TryValidate_RejectsInvalidCampaigns(CreateCampaignRequest? request)
    {
        var isValid = CampaignRequestValidator.TryValidate(request, out var validated, out var error);

        Assert.False(isValid);
        Assert.Null(validated);
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    public static IEnumerable<object?[]> InvalidRequests()
    {
        yield return [null];
        yield return [new CreateCampaignRequest("", "Update", "Body", [new("user@example.com", null)])];
        yield return [new CreateCampaignRequest("Notices", " ", "Body", [new("user@example.com", null)])];
        yield return [new CreateCampaignRequest("Notices", "Update", " ", [new("user@example.com", null)])];
        yield return [new CreateCampaignRequest("Notices", "Update", "Body", [])];
        yield return [new CreateCampaignRequest("Notices", "Update", "Body", [null])];
        yield return [new CreateCampaignRequest("Notices", "Update", "Body", [new("not-an-email", null)])];
        yield return [new CreateCampaignRequest("Notices", "Update", "Body", [new("user@example.com", new string('n', 201))])];
    }
}
