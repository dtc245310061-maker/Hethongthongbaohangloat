using System.ComponentModel.DataAnnotations;

namespace Admin.Web.Models;

public sealed class DashboardViewModel
{
    public int TotalCampaigns { get; set; }
    public int PendingCount { get; set; }
    public int ProcessingCount { get; set; }
    public int SentCount { get; set; }
    public int FailedCount { get; set; }
    public IReadOnlyList<CampaignSummaryResponse> RecentCampaigns { get; set; } = [];
    public string? ErrorMessage { get; set; }
}

public sealed class CampaignListViewModel
{
    public IReadOnlyList<CampaignSummaryResponse> Campaigns { get; set; } = [];
    public int Total { get; set; }
    public int Skip { get; set; }
    public int Take { get; set; }
    public int CurrentPage { get; set; } = 1;
    public int TotalPages { get; set; }
    public bool HasPreviousPage => CurrentPage > 1;
    public bool HasNextPage => CurrentPage < TotalPages;
    public string? ErrorMessage { get; set; }
}

public sealed class CampaignDetailsViewModel
{
    public CampaignDetailsResponse? Campaign { get; set; }
    public IReadOnlyList<DeliveryResponse> Deliveries { get; set; } = [];
    public string? StatusFilter { get; set; }
    public bool CanRetryFailedDeliveries { get; set; }
    public int Skip { get; set; }
    public int Take { get; set; }
    public bool HasNextPage { get; set; }
    public string? ErrorMessage { get; set; }
}

public static class CampaignDeliveryPolicy
{
    public const int MaximumAttempts = 3;
}

public sealed class CampaignFormViewModel
{
    [Required(ErrorMessage = "Vui lòng nhập tên chiến dịch.")]
    [StringLength(200, ErrorMessage = "Tên chiến dịch tối đa 200 ký tự.")]
    [Display(Name = "Tên chiến dịch")]
    public string Name { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng nhập tiêu đề thông báo.")]
    [StringLength(300, ErrorMessage = "Tiêu đề tối đa 300 ký tự.")]
    [Display(Name = "Tiêu đề")]
    public string Subject { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng nhập nội dung thông báo.")]
    [StringLength(20_000, ErrorMessage = "Nội dung tối đa 20.000 ký tự.")]
    [Display(Name = "Nội dung")]
    public string Body { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng nhập ít nhất một người nhận.")]
    [Display(Name = "Danh sách người nhận")]
    public string RecipientsText { get; set; } = string.Empty;
}

public sealed class DeliveryAttemptsViewModel
{
    public Guid CampaignId { get; set; }
    public Guid DeliveryId { get; set; }
    public string? RecipientEmail { get; set; }
    public string? RecipientName { get; set; }
    public IReadOnlyList<DeliveryAttemptResponse> Attempts { get; set; } = [];
    public string? ErrorMessage { get; set; }
}
