using System.Net;

namespace Admin.Web.Services;

public sealed class CampaignApiException(HttpStatusCode statusCode, string message, Exception? innerException = null)
    : Exception(message, innerException)
{
    public HttpStatusCode StatusCode { get; } = statusCode;
}
