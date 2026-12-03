using System.Net;
using Admin.Web.Services;
using Microsoft.AspNetCore.Mvc;

namespace Admin.Web.Controllers;

public abstract class CampaignControllerBase(ILogger logger) : Controller
{
    protected string? LastApiError { get; private set; }

    protected bool TryHandleApiError(Exception exception)
    {
        switch (exception)
        {
            case CampaignApiException apiException:
                logger.LogWarning(
                    "Campaign API request returned HTTP {StatusCode}: {Message}",
                    (int)apiException.StatusCode,
                    apiException.Message);
                LastApiError = apiException.Message;
                break;
            case HttpRequestException requestException:
                logger.LogError(requestException, "Campaign API could not be reached.");
                LastApiError = "Không thể kết nối Campaign API. Hãy kiểm tra API và địa chỉ cấu hình.";
                break;
            case TaskCanceledException when !HttpContext.RequestAborted.IsCancellationRequested:
                logger.LogWarning("Campaign API request timed out.");
                LastApiError = "Campaign API phản hồi quá thời gian chờ. Vui lòng thử lại.";
                break;
            default:
                return false;
        }

        ViewData["ApiError"] = LastApiError;
        return true;
    }

    protected static bool IsNotFound(Exception exception) =>
        exception is CampaignApiException { StatusCode: HttpStatusCode.NotFound };
}
