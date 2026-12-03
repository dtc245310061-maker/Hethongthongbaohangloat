using Admin.Web.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllersWithViews();

var campaignApiBaseUrl = builder.Configuration["CampaignApi:BaseUrl"];
if (!Uri.TryCreate(campaignApiBaseUrl, UriKind.Absolute, out var campaignApiUri)
    || campaignApiUri.Scheme is not ("http" or "https"))
{
    throw new InvalidOperationException(
        "CampaignApi:BaseUrl must be an absolute HTTP or HTTPS URL.");
}

builder.Services.AddHttpClient<CampaignApiClient>(client =>
{
    client.BaseAddress = campaignApiUri;
    client.Timeout = TimeSpan.FromSeconds(20);
});

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseRouting();

app.UseAuthorization();

app.MapStaticAssets();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();


app.Run();
