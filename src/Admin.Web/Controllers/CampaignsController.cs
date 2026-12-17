using System.ComponentModel.DataAnnotations;
using Admin.Web.Models;
using Admin.Web.Services;
using Microsoft.AspNetCore.Mvc;

namespace Admin.Web.Controllers;

[Route("campaigns")]
public sealed class CampaignsController(
    CampaignApiClient campaignApi,
    ILogger<CampaignsController> logger) : CampaignControllerBase(logger)
{
    private const int CampaignListPageSize = 10;
    private const int DefaultPageSize = 50;
    private const int ApiPageSize = 200;
    private const int MaximumRecipients = 10_000;

    [HttpGet("")]
    public async Task<IActionResult> Index(int page = 1, int take = CampaignListPageSize, CancellationToken cancellationToken = default)
    {
        var allowedPageSizes = new[] { 5, 10, 20, 50 };
        if (!allowedPageSizes.Contains(take))
        {
            take = CampaignListPageSize;
        }

        if (page < 1)
        {
            page = 1;
        }

        var model = new CampaignListViewModel { Take = take, CurrentPage = page };
        try
        {
            var response = await campaignApi.GetCampaignsAsync((page - 1) * take, take, cancellationToken);
            model.Campaigns = response.Campaigns;
            model.Total = response.Total;
            model.TotalPages = model.Total == 0
                ? 1
                : (int)Math.Ceiling(model.Total / (double)model.Take);

            if (page > model.TotalPages)
            {
                page = model.TotalPages;
                model.CurrentPage = page;
                model.Skip = (page - 1) * take;
                response = await campaignApi.GetCampaignsAsync(model.Skip, take, cancellationToken);
                model.Campaigns = response.Campaigns;
            }
            else
            {
                model.Skip = (page - 1) * take;
            }
        }
        catch (Exception exception) when (TryHandleApiError(exception))
        {
            model.ErrorMessage = LastApiError;
        }

        return View(model);
    }

    [HttpGet("create")]
    public IActionResult Create() => View(new CampaignFormViewModel());

    [HttpPost("create")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(CampaignFormViewModel model, CancellationToken cancellationToken)
    {
        if (!TryBuildRequest(model, out var request))
        {
            return View(model);
        }

        try
        {
            var created = await campaignApi.CreateCampaignAsync(request, cancellationToken);
            TempData["Success"] = $"Đã tạo chiến dịch với {created.RecipientCount} người nhận.";
            return RedirectToAction(nameof(Details), new { id = created.Id });
        }
        catch (Exception exception) when (TryHandleApiError(exception))
        {
            ModelState.AddModelError(string.Empty, LastApiError!);
            return View(model);
        }
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Details(
        Guid id,
        string? status = null,
        int skip = 0,
        int take = DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        var model = new CampaignDetailsViewModel
        {
            StatusFilter = status,
            Skip = skip,
            Take = take
        };

        try
        {
            model.Campaign = await campaignApi.GetCampaignAsync(id, cancellationToken);
            if (model.Campaign.FailedCount > 0)
            {
                model.CanRetryFailedDeliveries = await HasRetryEligibleFailureAsync(
                    id,
                    model.Campaign.FailedCount,
                    cancellationToken);
            }

            model.Deliveries = await campaignApi.GetDeliveriesAsync(id, status, skip, take, cancellationToken);
            model.HasNextPage = model.Deliveries.Count == take;
        }
        catch (Exception exception) when (TryHandleApiError(exception))
        {
            if (IsNotFound(exception))
            {
                return NotFound("Không tìm thấy chiến dịch hoặc dữ liệu yêu cầu.");
            }

            model.ErrorMessage = LastApiError;
        }

        return View(model);
    }

    [HttpGet("{id:guid}/edit")]
    public async Task<IActionResult> Edit(Guid id, CancellationToken cancellationToken)
    {
        ViewData["CampaignId"] = id;
        try
        {
            var campaign = await campaignApi.GetCampaignAsync(id, cancellationToken);
            if (!string.Equals(campaign.Status, "Draft", StringComparison.OrdinalIgnoreCase))
            {
                TempData["Error"] = "Chỉ có thể chỉnh sửa chiến dịch ở trạng thái Nháp.";
                return RedirectToAction(nameof(Details), new { id });
            }

            var recipients = await GetAllDeliveriesAsync(id, campaign, cancellationToken);
            var model = new CampaignFormViewModel
            {
                Name = campaign.Name,
                Subject = campaign.Subject,
                Body = campaign.Body,
                RecipientsText = string.Join(
                    Environment.NewLine,
                    recipients.Select(recipient => recipient.RecipientName is null
                        ? recipient.RecipientEmail
                        : $"{recipient.RecipientEmail} | {recipient.RecipientName}"))
            };
            ViewData["CampaignId"] = id;
            return View(model);
        }
        catch (Exception exception) when (TryHandleApiError(exception))
        {
            if (IsNotFound(exception))
            {
                return NotFound("Không tìm thấy chiến dịch.");
            }

            return View("Edit", new CampaignFormViewModel());
        }
    }

    [HttpPost("{id:guid}/edit")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(Guid id, CampaignFormViewModel model, CancellationToken cancellationToken)
    {
        ViewData["CampaignId"] = id;
        if (!TryBuildRequest(model, out var request))
        {
            return View(model);
        }

        try
        {
            await campaignApi.UpdateCampaignAsync(id, request, cancellationToken);
            TempData["Success"] = "Đã cập nhật chiến dịch và danh sách người nhận.";
            return RedirectToAction(nameof(Details), new { id });
        }
        catch (Exception exception) when (TryHandleApiError(exception))
        {
            if (IsNotFound(exception))
            {
                return NotFound("Không tìm thấy chiến dịch.");
            }

            ModelState.AddModelError(string.Empty, LastApiError!);
            return View(model);
        }
    }

    [HttpPost("{id:guid}/start")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Start(Guid id, CancellationToken cancellationToken)
    {
        try
        {
            var result = await campaignApi.StartCampaignAsync(id, cancellationToken);
            TempData["Success"] = $"Đã bắt đầu chiến dịch; {result.QueuedJobCount ?? 0} thông báo được đưa vào hàng đợi.";
        }
        catch (Exception exception) when (TryHandleApiError(exception))
        {
            TempData["Error"] = LastApiError;
        }

        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost("{id:guid}/retry")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Retry(Guid id, CancellationToken cancellationToken)
    {
        try
        {
            var result = await campaignApi.RetryCampaignAsync(id, cancellationToken);
            TempData["Success"] = $"Đã xếp lại {result.RetriedJobCount ?? 0} thông báo thất bại còn lượt gửi.";
        }
        catch (Exception exception) when (TryHandleApiError(exception))
        {
            TempData["Error"] = LastApiError;
        }

        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpGet("{id:guid}/deliveries/{deliveryId:guid}/attempts")]
    public async Task<IActionResult> Attempts(
        Guid id,
        Guid deliveryId,
        string? recipientEmail = null,
        string? recipientName = null,
        CancellationToken cancellationToken = default)
    {
        var model = new DeliveryAttemptsViewModel
        {
            CampaignId = id,
            DeliveryId = deliveryId,
            RecipientEmail = recipientEmail,
            RecipientName = recipientName
        };

        try
        {
            model.Attempts = await campaignApi.GetDeliveryAttemptsAsync(id, deliveryId, cancellationToken);
        }
        catch (Exception exception) when (TryHandleApiError(exception))
        {
            if (IsNotFound(exception))
            {
                return NotFound("Không tìm thấy chiến dịch hoặc người nhận.");
            }

            model.ErrorMessage = LastApiError;
        }

        return View(model);
    }

    private bool TryBuildRequest(CampaignFormViewModel model, out CampaignWriteRequest request)
    {
        request = new CampaignWriteRequest(model.Name, model.Subject, model.Body, []);
        if (!ModelState.IsValid)
        {
            return false;
        }

        var emailValidator = new EmailAddressAttribute();
        var recipients = new List<CreateRecipientRequest>();
        var lines = model.RecipientsText.Split(
            ['\r', '\n'],
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Length is 0 or > MaximumRecipients)
        {
            ModelState.AddModelError(
                nameof(model.RecipientsText),
                $"Danh sách phải có từ 1 đến {MaximumRecipients} người nhận.");
            return false;
        }

        foreach (var line in lines)
        {
            var separator = line.IndexOf('|');
            var email = (separator < 0 ? line : line[..separator]).Trim();
            var name = separator < 0 ? null : line[(separator + 1)..].Trim();
            if (email.Length > 320 || !emailValidator.IsValid(email) || name?.Length > 200)
            {
                ModelState.AddModelError(
                    nameof(model.RecipientsText),
                    $"Dòng người nhận không hợp lệ: {line}");
                return false;
            }

            recipients.Add(new CreateRecipientRequest(email, string.IsNullOrEmpty(name) ? null : name));
        }

        request = new CampaignWriteRequest(model.Name.Trim(), model.Subject.Trim(), model.Body, recipients);
        return true;
    }

    private async Task<IReadOnlyList<DeliveryResponse>> GetAllDeliveriesAsync(
        Guid campaignId,
        CampaignDetailsResponse campaign,
        CancellationToken cancellationToken)
    {
        var expectedCount = campaign.PendingCount + campaign.ProcessingCount + campaign.SentCount + campaign.FailedCount;
        var recipients = new List<DeliveryResponse>(expectedCount);
        for (var skip = 0; skip < expectedCount; skip += ApiPageSize)
        {
            var page = await campaignApi.GetDeliveriesAsync(
                campaignId,
                status: null,
                skip,
                ApiPageSize,
                cancellationToken);
            if (page.Count == 0)
            {
                throw new InvalidOperationException("Campaign API returned an incomplete recipient list.");
            }

            recipients.AddRange(page);
        }

        return recipients;
    }

    private async Task<bool> HasRetryEligibleFailureAsync(
        Guid campaignId,
        int failedCount,
        CancellationToken cancellationToken)
    {
        for (var skip = 0; skip < failedCount; skip += ApiPageSize)
        {
            var failures = await campaignApi.GetDeliveriesAsync(
                campaignId,
                status: "Failed",
                skip,
                ApiPageSize,
                cancellationToken);
            if (failures.Count == 0)
            {
                throw new InvalidOperationException("Campaign API returned an incomplete failed-delivery list.");
            }

            if (failures.Any(delivery => delivery.AttemptCount < CampaignDeliveryPolicy.MaximumAttempts))
            {
                return true;
            }
        }

        return false;
    }
}
