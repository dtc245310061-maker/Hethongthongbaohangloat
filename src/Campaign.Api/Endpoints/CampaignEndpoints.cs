using System.ComponentModel.DataAnnotations;
using Campaign.Api.Contracts;
using Microsoft.EntityFrameworkCore;
using Notification.Persistence;
using Notification.Persistence.Domain;
using CampaignEntity = Notification.Persistence.Domain.Campaign;

namespace Campaign.Api.Endpoints;

public static class CampaignEndpoints
{
    private const int MaximumRecipients = 10_000;

    public static RouteGroupBuilder MapCampaignEndpoints(this RouteGroupBuilder group)
    {
        group.MapPost("/", CreateAsync).WithName("CreateCampaign");
        group.MapGet("/", ListAsync).WithName("ListCampaigns");
        group.MapGet("/{id:guid}", GetAsync).WithName("GetCampaign");
        group.MapPost("/{id:guid}/start", StartAsync).WithName("StartCampaign");
        group.MapPost("/{id:guid}/retry", RetryFailedAsync).WithName("RetryFailedDeliveries");
        group.MapGet("/{id:guid}/deliveries", ListDeliveriesAsync).WithName("ListCampaignDeliveries");
        return group;
    }

    private static async Task<IResult> CreateAsync(
        CreateCampaignRequest request,
        NotificationDbContext database,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > 200)
        {
            return Results.BadRequest(new { error = "Name is required and must be at most 200 characters." });
        }

        if (string.IsNullOrWhiteSpace(request.Subject) || request.Subject.Trim().Length > 300)
        {
            return Results.BadRequest(new { error = "Subject is required and must be at most 300 characters." });
        }

        if (string.IsNullOrWhiteSpace(request.Body) || request.Body.Length > 20_000)
        {
            return Results.BadRequest(new { error = "Body is required and must be at most 20000 characters." });
        }

        if (request.Recipients is null || request.Recipients.Count is 0 or > MaximumRecipients)
        {
            return Results.BadRequest(new { error = $"Provide between 1 and {MaximumRecipients} recipients." });
        }

        var emailValidator = new EmailAddressAttribute();
        var recipients = new List<(string Email, string? Name)>();
        foreach (var recipient in request.Recipients)
        {
            var email = recipient.Email?.Trim();
            var name = recipient.Name?.Trim();
            if (string.IsNullOrWhiteSpace(email)
                || email.Length > 320
                || !emailValidator.IsValid(email)
                || name?.Length > 200)
            {
                return Results.BadRequest(new { error = "Each recipient must have a valid email and a name up to 200 characters." });
            }

            recipients.Add((email, string.IsNullOrEmpty(name) ? null : name));
        }

        recipients = recipients
            .DistinctBy(recipient => recipient.Email, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var now = DateTimeOffset.UtcNow;
        var campaign = new CampaignEntity
        {
            Id = Guid.NewGuid(),
            Name = request.Name.Trim(),
            Subject = request.Subject.Trim(),
            Body = request.Body,
            CreatedAtUtc = now,
            Deliveries = recipients.Select(recipient => new Delivery
            {
                Id = Guid.NewGuid(),
                RecipientEmail = recipient.Email,
                RecipientName = recipient.Name,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            }).ToList()
        };

        database.Campaigns.Add(campaign);
        await database.SaveChangesAsync(cancellationToken);

        return Results.Created($"/campaigns/{campaign.Id}", new
        {
            campaign.Id,
            campaign.Name,
            campaign.Status,
            RecipientCount = campaign.Deliveries.Count,
            campaign.CreatedAtUtc
        });
    }

    private static async Task<IResult> ListAsync(
        NotificationDbContext database,
        int skip = 0,
        int take = 50,
        CancellationToken cancellationToken = default)
    {
        if (skip < 0 || take is < 1 or > 200)
        {
            return Results.BadRequest(new { error = "Skip must be non-negative and take must be between 1 and 200." });
        }

        var campaigns = database.Campaigns.AsNoTracking();
        var total = await campaigns.CountAsync(cancellationToken);
        var results = await campaigns
            .OrderByDescending(campaign => campaign.CreatedAtUtc)
            .Skip(skip)
            .Take(take)
            .Select(campaign => new CampaignSummaryResponse(
                campaign.Id,
                campaign.Name,
                campaign.Subject,
                campaign.Status,
                campaign.CreatedAtUtc,
                campaign.StartedAtUtc,
                campaign.Deliveries.Count(delivery =>
                    delivery.Status == DeliveryStatus.Pending || delivery.Status == DeliveryStatus.Processing),
                campaign.Deliveries.Count(delivery => delivery.Status == DeliveryStatus.Sent),
                campaign.Deliveries.Count(delivery => delivery.Status == DeliveryStatus.Failed)))
            .ToListAsync(cancellationToken);

        return Results.Ok(new CampaignListResponse(results, total, skip, take));
    }

    private static async Task<IResult> GetAsync(
        Guid id,
        NotificationDbContext database,
        CancellationToken cancellationToken)
    {
        var campaign = await database.Campaigns
            .AsNoTracking()
            .Where(item => item.Id == id)
            .Select(item => new CampaignDetailsResponse(
                item.Id,
                item.Name,
                item.Subject,
                item.Body,
                item.Status,
                item.CreatedAtUtc,
                item.StartedAtUtc,
                item.Deliveries.Count(delivery =>
                    delivery.Status == DeliveryStatus.Pending || delivery.Status == DeliveryStatus.Processing),
                item.Deliveries.Count(delivery => delivery.Status == DeliveryStatus.Sent),
                item.Deliveries.Count(delivery => delivery.Status == DeliveryStatus.Failed)))
            .SingleOrDefaultAsync(cancellationToken);

        return campaign is null ? Results.NotFound() : Results.Ok(campaign);
    }

    private static async Task<IResult> StartAsync(
        Guid id,
        NotificationDbContext database,
        CancellationToken cancellationToken)
    {
        var campaign = await database.Campaigns
            .Include(item => item.Deliveries)
            .SingleOrDefaultAsync(item => item.Id == id, cancellationToken);

        if (campaign is null)
        {
            return Results.NotFound();
        }

        if (campaign.Status != CampaignStatus.Draft)
        {
            return Results.Conflict(new { error = "Only draft campaigns can be started." });
        }

        if (campaign.Deliveries.Count == 0)
        {
            return Results.Conflict(new { error = "A campaign without recipients cannot be started." });
        }

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        campaign.Status = CampaignStatus.Running;
        campaign.StartedAtUtc = DateTimeOffset.UtcNow;
        var outboxMessages = campaign.Deliveries
            .Where(delivery => delivery.Status == DeliveryStatus.Pending)
            .Select(delivery => new OutboxMessage
            {
                Id = Guid.NewGuid(),
                DeliveryId = delivery.Id,
                CampaignId = campaign.Id,
                CreatedAtUtc = DateTimeOffset.UtcNow
            })
            .ToList();
        database.OutboxMessages.AddRange(outboxMessages);
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return Results.Accepted($"/campaigns/{campaign.Id}", new
        {
            campaign.Id,
            campaign.Status,
            RecipientCount = campaign.Deliveries.Count,
            QueuedJobCount = outboxMessages.Count
        });
    }

    private static async Task<IResult> ListDeliveriesAsync(
        Guid id,
        NotificationDbContext database,
        string? status = null,
        int skip = 0,
        int take = 50,
        CancellationToken cancellationToken = default)
    {
        if (skip < 0 || take is < 1 or > 200)
        {
            return Results.BadRequest(new { error = "Skip must be non-negative and take must be between 1 and 200." });
        }

        if (!await database.Campaigns.AnyAsync(campaign => campaign.Id == id, cancellationToken))
        {
            return Results.NotFound();
        }

        var deliveries = database.Deliveries
            .AsNoTracking()
            .Where(delivery => delivery.CampaignId == id);

        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<DeliveryStatus>(status, ignoreCase: true, out var deliveryStatus)
                || !Enum.IsDefined(deliveryStatus))
            {
                return Results.BadRequest(new { error = "Status must be Pending, Processing, Sent or Failed." });
            }

            deliveries = deliveries.Where(delivery => delivery.Status == deliveryStatus);
        }

        var results = await deliveries
            .OrderBy(delivery => delivery.CreatedAtUtc)
            .ThenBy(delivery => delivery.Id)
            .Skip(skip)
            .Take(take)
            .Select(delivery => new DeliveryResponse(
                delivery.Id,
                delivery.RecipientEmail,
                delivery.RecipientName,
                delivery.Status,
                delivery.AttemptCount,
                delivery.LastError,
                delivery.CreatedAtUtc,
                delivery.UpdatedAtUtc,
                delivery.SentAtUtc))
            .ToListAsync(cancellationToken);

        return Results.Ok(results);
    }

    private static async Task<IResult> RetryFailedAsync(
        Guid id,
        NotificationDbContext database,
        CancellationToken cancellationToken)
    {
        var campaign = await database.Campaigns
            .Include(item => item.Deliveries)
            .SingleOrDefaultAsync(item => item.Id == id, cancellationToken);

        if (campaign is null)
        {
            return Results.NotFound();
        }

        var failedDeliveries = campaign.Deliveries
            .Where(delivery => delivery.Status == DeliveryStatus.Failed)
            .ToList();
        if (failedDeliveries.Count == 0)
        {
            return Results.Conflict(new { error = "The campaign has no failed deliveries to retry." });
        }

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var now = DateTimeOffset.UtcNow;
        foreach (var delivery in failedDeliveries)
        {
            delivery.Status = DeliveryStatus.Pending;
            delivery.LastError = null;
            delivery.UpdatedAtUtc = now;
        }

        campaign.Status = CampaignStatus.Running;
        campaign.CompletedAtUtc = null;
        var outboxMessages = failedDeliveries.Select(delivery => new OutboxMessage
        {
            Id = Guid.NewGuid(),
            DeliveryId = delivery.Id,
            CampaignId = campaign.Id,
            CreatedAtUtc = now
        });
        database.OutboxMessages.AddRange(outboxMessages);
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return Results.Accepted($"/campaigns/{campaign.Id}", new
        {
            campaign.Id,
            campaign.Status,
            RetriedJobCount = failedDeliveries.Count
        });
    }
}
