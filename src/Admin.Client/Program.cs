using System.Net;
using System.Text.Json;

var baseUrl = Environment.GetEnvironmentVariable("CAMPAIGN_API_URL") ?? "http://localhost:8080";
if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var apiUri))
{
    throw new InvalidOperationException("CAMPAIGN_API_URL must be an absolute URL.");
}

using var httpClient = new HttpClient { BaseAddress = new Uri(apiUri.ToString().TrimEnd('/') + "/") };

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

    var recipients = new List<object>();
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
        recipients.Add(new { email, name = recipientName });
    }

    var requestBody = new { name, subject, body, recipients };
    await SendAsync(HttpMethod.Post, "campaigns", requestBody);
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

    Console.WriteLine(responseBody);
}
