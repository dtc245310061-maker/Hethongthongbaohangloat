using System.Diagnostics;
using Admin.Web.Models;
using Admin.Web.Services;
using Microsoft.AspNetCore.Mvc;

namespace Admin.Web.Controllers;

public sealed class HomeController(
    CampaignApiClient campaignApi,
    ILogger<HomeController> logger) : CampaignControllerBase(logger)
{
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var model = new DashboardViewModel();
        const int pageSize = 200;

        try
        {
            var firstPage = await campaignApi.GetCampaignsAsync(0, pageSize, cancellationToken);
            model.TotalCampaigns = firstPage.Total;
            model.RecentCampaigns = firstPage.Campaigns.Take(8).ToList();
            AddCounts(model, firstPage.Campaigns);

            for (var skip = firstPage.Campaigns.Count; skip < firstPage.Total; skip += pageSize)
            {
                var page = await campaignApi.GetCampaignsAsync(skip, pageSize, cancellationToken);
                if (page.Campaigns.Count == 0)
                {
                    throw new InvalidOperationException("Campaign API returned an empty page before the reported total.");
                }

                AddCounts(model, page.Campaigns);
            }
        }
        catch (Exception exception) when (TryHandleApiError(exception))
        {
            model.ErrorMessage = LastApiError;
        }

        return View(model);
    }

    public IActionResult Privacy() => View();

    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error() =>
        View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });

    private static void AddCounts(DashboardViewModel model, IEnumerable<CampaignSummaryResponse> campaigns)
    {
        foreach (var campaign in campaigns)
        {
            model.PendingCount += campaign.PendingCount;
            model.ProcessingCount += campaign.ProcessingCount;
            model.SentCount += campaign.SentCount;
            model.FailedCount += campaign.FailedCount;
        }
    }
}
