using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

var baseUrl = Environment.GetEnvironmentVariable("CAMPAIGN_API_URL") ?? "http://localhost:8080";
if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var apiUri))
{
    throw new InvalidOperationException("CAMPAIGN_API_URL must be an absolute URL.");
}

using var httpClient = new HttpClient { BaseAddress = new Uri(apiUri.ToString().TrimEnd('/') + "/") };
var jsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web)
{
    PropertyNameCaseInsensitive = true,
    WriteIndented = true
};

Console.WriteLine($"Campaign Admin Client — API: {httpClient.BaseAddress}");
while (true)
{
    Console.WriteLine();
    Console.WriteLine("1. Danh sach chien dich");
    Console.WriteLine("2. Tao chien dich");
    Console.WriteLine("3. Xem chi tiet chien dich");
    Console.WriteLine("4. Bat dau chien dich");
    Console.WriteLine("5. Xem ket qua gui");
    Console.WriteLine("6. Chay lai job that bai");
    Console.WriteLine("7. Chinh sua chien dich Draft");
    Console.WriteLine("8. Xem lich su gui cua nguoi nhan");
    Console.WriteLine("0. Thoat");
    Console.Write("Chon chuc nang: ");

    switch (Console.ReadLine()?.Trim())
    {
        case "1":
            await SendAsync(HttpMethod.Get, "campaigns");
            break;
        case "2":
            await CreateCampaignAsync();
            break;
        case "3":
            if (TryReadCampaignId(out var detailId))
            {
                await SendAsync(HttpMethod.Get, $"campaigns/{detailId}");
            }
            break;
        case "4":
            if (TryReadCampaignId(out var startId))
            {
                await SendAsync(HttpMethod.Post, $"campaigns/{startId}/start");
            }
            break;
        case "5":
            if (TryReadCampaignId(out var deliveriesId))
            {
                Console.Write("Loc trang thai (bo trong de xem tat ca): ");
                var status = Console.ReadLine()?.Trim();
                var query = string.IsNullOrEmpty(status) ? string.Empty : $"?status={Uri.EscapeDataString(status)}";
                await SendAsync(HttpMethod.Get, $"campaigns/{deliveriesId}/deliveries{query}");
            }
            break;
        case "6":
            if (TryReadCampaignId(out var retryId))
            {
                await SendAsync(HttpMethod.Post, $"campaigns/{retryId}/retry");
            }
            break;
        case "7":
            await EditCampaignAsync();
            break;
        case "8":
            await ListAttemptsAsync();
            break;
        case "0":
            return;
        default:
            Console.WriteLine("Lua chon khong hop le.");
            break;
    }
}

async Task CreateCampaignAsync()
{
    Console.Write("Ten chien dich: ");
    var name = Console.ReadLine();
    Console.Write("Tieu de thong bao: ");
    var subject = Console.ReadLine();
    Console.Write("Noi dung: ");
    var body = Console.ReadLine();

    var recipients = ReadRecipients();
    var requestBody = new { name, subject, body, recipients };
    await SendAsync(HttpMethod.Post, "campaigns", requestBody);
}

async Task EditCampaignAsync()
{
    if (!TryReadCampaignId(out var campaignId))
    {
        return;
    }

    using var campaignResponse = await httpClient.GetAsync($"campaigns/{campaignId}");
    if (!campaignResponse.IsSuccessStatusCode)
    {
        await PrintResponseAsync(campaignResponse);
        return;
    }

    var campaign = await campaignResponse.Content.ReadFromJsonAsync<AdminCampaignDetails>(jsonOptions)
        ?? throw new InvalidOperationException("The API returned an empty campaign response.");
    if (!string.Equals(campaign.Status, "Draft", StringComparison.OrdinalIgnoreCase))
    {
        Console.WriteLine("Chi chien dich Draft moi co the chinh sua.");
        return;
    }

    var existingRecipients = new List<AdminRecipient>();
    for (var skip = 0; ; skip += 200)
    {
        using var response = await httpClient.GetAsync(
            $"campaigns/{campaignId}/deliveries?skip={skip}&take=200");
        if (!response.IsSuccessStatusCode)
        {
            await PrintResponseAsync(response);
            return;
        }

        var page = await response.Content.ReadFromJsonAsync<List<AdminRecipient>>(jsonOptions)
            ?? throw new InvalidOperationException("The API returned an empty delivery page.");
        existingRecipients.AddRange(page);
        if (page.Count < 200)
        {
            break;
        }
    }

    Console.WriteLine($"Dang sua: {campaign.Name} ({existingRecipients.Count} nguoi nhan)");
    var name = ReadOrKeep("Ten chien dich", campaign.Name);
    var subject = ReadOrKeep("Tieu de thong bao", campaign.Subject);
    var body = ReadOrKeep("Noi dung", campaign.Body);
    Console.Write("Thay danh sach nguoi nhan? (y/N): ");
    var replaceRecipients = string.Equals(Console.ReadLine()?.Trim(), "y", StringComparison.OrdinalIgnoreCase);
    var recipients = replaceRecipients
        ? ReadRecipients()
        : existingRecipients.Select(item => new RecipientInput(item.RecipientEmail, item.RecipientName)).ToList();

    await SendAsync(
        HttpMethod.Put,
        $"campaigns/{campaignId}",
        new UpdateCampaignInput(name, subject, body, recipients));
}

async Task ListAttemptsAsync()
{
    if (!TryReadCampaignId(out var campaignId))
    {
        return;
    }

    Console.Write("Delivery ID: ");
    if (!Guid.TryParse(Console.ReadLine(), out var deliveryId))
    {
        Console.WriteLine("Delivery ID khong hop le.");
        return;
    }

    await SendAsync(
        HttpMethod.Get,
        $"campaigns/{campaignId}/deliveries/{deliveryId}/attempts");
}

List<RecipientInput> ReadRecipients()
{
    var recipients = new List<RecipientInput>();
    while (true)
    {
        Console.Write("Email nguoi nhan (bo trong de ket thuc): ");
        var email = Console.ReadLine()?.Trim();
        if (string.IsNullOrEmpty(email))
        {
            break;
        }

        Console.Write("Ten nguoi nhan (co the bo trong): ");
        var recipientName = Console.ReadLine();
        recipients.Add(new RecipientInput(email, string.IsNullOrWhiteSpace(recipientName) ? null : recipientName.Trim()));
    }

    return recipients;
}

string ReadOrKeep(string label, string currentValue)
{
    Console.Write($"{label} [{currentValue}]: ");
    var value = Console.ReadLine();
    return string.IsNullOrWhiteSpace(value) ? currentValue : value.Trim();
}

bool TryReadCampaignId(out Guid id)
{
    Console.Write("Campaign ID: ");
    if (Guid.TryParse(Console.ReadLine(), out id))
    {
        return true;
    }

    Console.WriteLine("Campaign ID khong hop le.");
    return false;
}

async Task SendAsync(HttpMethod method, string path, object? body = null)
{
    using var request = new HttpRequestMessage(method, path);
    if (body is not null)
    {
        request.Content = new StringContent(JsonSerializer.Serialize(body), System.Text.Encoding.UTF8, "application/json");
    }

    using var response = await httpClient.SendAsync(request);
    var responseBody = await response.Content.ReadAsStringAsync();
    Console.WriteLine($"HTTP {(int)response.StatusCode} {response.StatusCode}");
    if (response.StatusCode == HttpStatusCode.NoContent || string.IsNullOrWhiteSpace(responseBody))
    {
        return;
    }

    WriteResponseBody(responseBody);
}

async Task PrintResponseAsync(HttpResponseMessage response)
{
    var responseBody = await response.Content.ReadAsStringAsync();
    Console.WriteLine($"HTTP {(int)response.StatusCode} {response.StatusCode}");
    if (!string.IsNullOrWhiteSpace(responseBody))
    {
        WriteResponseBody(responseBody);
    }
}

void WriteResponseBody(string responseBody)
{
    try
    {
        using var document = JsonDocument.Parse(responseBody);
        Console.WriteLine(JsonSerializer.Serialize(document.RootElement, jsonOptions));
    }
    catch (JsonException)
    {
        Console.WriteLine(responseBody);
    }
}

sealed record AdminCampaignDetails(string Name, string Subject, string Body, string Status);

sealed record AdminRecipient(string RecipientEmail, string? RecipientName);

sealed record RecipientInput(string Email, string? Name);

sealed record UpdateCampaignInput(
    string Name,
    string Subject,
    string Body,
    IReadOnlyList<RecipientInput> Recipients);
