using Campaign.Api.Contracts;
using Campaign.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Notification.Persistence;
using Notification.Persistence.Domain;
using CampaignEntity = Notification.Persistence.Domain.Campaign;

namespace Campaign.Api.Endpoints;

public static class CampaignEndpoints
{
    public static RouteGroupBuilder MapCampaignEndpoints(this RouteGroupBuilder group)
    {
        group.MapPost("/", CreateAsync)
            .WithName("CreateCampaign")
            .WithSummary("Create a draft campaign and its recipient deliveries.");
        group.MapGet("/", ListAsync)
            .WithName("ListCampaigns")
            .WithSummary("List campaigns with delivery counts.");
        group.MapGet("/{id:guid}", GetAsync)
            .WithName("GetCampaign")
            .WithSummary("Get campaign details and delivery statistics.");
        group.MapPut("/{id:guid}", UpdateDraftAsync)
            .WithName("UpdateDraftCampaign")
            .WithSummary("Replace campaign content and recipients while the campaign is a draft.");
        group.MapPost("/{id:guid}/start", StartAsync)
            .WithName("StartCampaign")
            .WithSummary("Queue pending deliveries for asynchronous processing.");
        group.MapPost("/{id:guid}/retry", RetryFailedAsync)
            .WithName("RetryFailedDeliveries")
            .WithSummary("Queue failed deliveries that have attempts remaining.");
        group.MapGet("/{id:guid}/deliveries", ListDeliveriesAsync)
            .WithName("ListCampaignDeliveries")
            .WithSummary("List recipient delivery results, optionally filtered by status.");
        group.MapGet("/{id:guid}/deliveries/{deliveryId:guid}/attempts", ListDeliveryAttemptsAsync)
            .WithName("ListDeliveryAttempts")
            .WithSummary("List all send attempts and errors for one recipient delivery.");
        return group;
    }

    private static async Task<IResult> CreateAsync(
        CreateCampaignRequest? request,
        NotificationDbContext database,
        CancellationToken cancellationToken)
    {
        if (!CampaignRequestValidator.TryValidate(request, out var validatedRequest, out var error))
        {
            return Results.BadRequest(new { error });
        }

        var now = DateTimeOffset.UtcNow;
        var campaign = new CampaignEntity
        {
            Id = Guid.NewGuid(),
            Name = validatedRequest.Name,
            Subject = validatedRequest.Subject,
            Body = validatedRequest.Body,
            CreatedAtUtc = now,
            Deliveries = validatedRequest.Recipients.Select(recipient => new Delivery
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

    private static async Task<IResult> UpdateDraftAsync(
        Guid id,
        UpdateCampaignRequest? request,
        NotificationDbContext database,
        CancellationToken cancellationToken)
    {
        if (!CampaignRequestValidator.TryValidate(request, out var validatedRequest, out var error))
        {
            return Results.BadRequest(new { error });
        }

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await LockCampaignAsync(database, id, cancellationToken);
        var campaign = await database.Campaigns
            .Include(item => item.Deliveries)
            .SingleOrDefaultAsync(item => item.Id == id, cancellationToken);

        if (campaign is null)
        {
            return Results.NotFound();
        }

        if (campaign.Status != CampaignStatus.Draft)
        {
            return Results.Conflict(new { error = "Only draft campaigns can be edited." });
        }

        campaign.Name = validatedRequest.Name;
        campaign.Subject = validatedRequest.Subject;
        campaign.Body = validatedRequest.Body;
        var existingDeliveries = campaign.Deliveries;
        var commonRecipientCount = Math.Min(existingDeliveries.Count, validatedRequest.Recipients.Count);
        var now = DateTimeOffset.UtcNow;
        for (var index = 0; index < commonRecipientCount; index++)
        {
            existingDeliveries[index].RecipientEmail = validatedRequest.Recipients[index].Email;
            existingDeliveries[index].RecipientName = validatedRequest.Recipients[index].Name;
            existingDeliveries[index].UpdatedAtUtc = now;
        }

        if (existingDeliveries.Count > validatedRequest.Recipients.Count)
        {
            database.Deliveries.RemoveRange(existingDeliveries.Skip(validatedRequest.Recipients.Count));
        }
        else if (existingDeliveries.Count < validatedRequest.Recipients.Count)
        {
            database.Deliveries.AddRange(validatedRequest.Recipients
                .Skip(existingDeliveries.Count)
                .Select(recipient => new Delivery
                {
                    Id = Guid.NewGuid(),
                    CampaignId = campaign.Id,
                    RecipientEmail = recipient.Email,
                    RecipientName = recipient.Name,
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now
                }));
        }

        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return Results.Ok(new CampaignDetailsResponse(
            campaign.Id,
            campaign.Name,
            campaign.Subject,
            campaign.Body,
            campaign.Status,
            campaign.CreatedAtUtc,
            campaign.StartedAtUtc,
            validatedRequest.Recipients.Count,
            0,
            0,
            0));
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
                campaign.Deliveries.Count(delivery => delivery.Status == DeliveryStatus.Pending),
                campaign.Deliveries.Count(delivery => delivery.Status == DeliveryStatus.Processing),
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
            .Select(item => new
            {
                item.Id,
                item.Name,
                item.Subject,
                item.Body,
                item.Status,
                item.CreatedAtUtc,
                item.StartedAtUtc
            })
            .SingleOrDefaultAsync(cancellationToken);

        if (campaign is null)
        {
            return Results.NotFound();
        }

        var statuses = await database.Deliveries
            .AsNoTracking()
            .Where(delivery => delivery.CampaignId == id)
            .Select(delivery => delivery.Status)
            .ToListAsync(cancellationToken);
        var statistics = CampaignDeliveryStatistics.FromStatuses(statuses);

        return Results.Ok(new CampaignDetailsResponse(
            campaign.Id,
            campaign.Name,
            campaign.Subject,
            campaign.Body,
            campaign.Status,
            campaign.CreatedAtUtc,
            campaign.StartedAtUtc,
            statistics.PendingCount,
            statistics.ProcessingCount,
            statistics.SentCount,
            statistics.FailedCount));
    }

    private static async Task<IResult> StartAsync(
        Guid id,
        NotificationDbContext database,
        CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await LockCampaignAsync(database, id, cancellationToken);
        var campaign = await database.Campaigns
            .Include(item => item.Deliveries)
            .SingleOrDefaultAsync(item => item.Id == id, cancellationToken);

        if (campaign is null)
        {
            return Results.NotFound();
        }

        if (campaign.Deliveries.Count == 0)
        {
            return Results.Conflict(new { error = "A campaign without recipients cannot be started." });
        }

        var startedAtUtc = DateTimeOffset.UtcNow;
        if (!campaign.TryStart(startedAtUtc))
        {
            return Results.Conflict(new { error = "Only draft campaigns can be started." });
        }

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
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await LockCampaignAsync(database, id, cancellationToken);
        var campaign = await database.Campaigns
            .Include(item => item.Deliveries)
            .SingleOrDefaultAsync(item => item.Id == id, cancellationToken);

        if (campaign is null)
        {
            return Results.NotFound();
        }

        var failedDeliveries = campaign.Deliveries
            .Where(delivery =>
                delivery.Status == DeliveryStatus.Failed
                && delivery.AttemptCount < Delivery.MaximumAttempts)
            .ToList();
        if (failedDeliveries.Count == 0)
        {
            return Results.Conflict(new
            {
                error = "The campaign has no failed deliveries eligible for retry; each delivery is limited to 3 total attempts."
            });
        }

        var now = DateTimeOffset.UtcNow;
        foreach (var delivery in failedDeliveries)
        {
            delivery.Status = DeliveryStatus.Pending;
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

    private static async Task<IResult> ListDeliveryAttemptsAsync(
        Guid id,
        Guid deliveryId,
        NotificationDbContext database,
        CancellationToken cancellationToken)
    {
        if (!await database.Campaigns.AnyAsync(campaign => campaign.Id == id, cancellationToken))
        {
            return Results.NotFound();
        }

        var deliveryExists = await database.Deliveries.AnyAsync(
            delivery => delivery.Id == deliveryId && delivery.CampaignId == id,
            cancellationToken);
        if (!deliveryExists)
        {
            return Results.NotFound();
        }

        var attempts = await database.DeliveryAttempts
            .AsNoTracking()
            .Where(attempt => attempt.DeliveryId == deliveryId)
            .OrderBy(attempt => attempt.AttemptNumber)
            .Select(attempt => new DeliveryAttemptResponse(
                attempt.AttemptNumber,
                attempt.Status,
                attempt.Error,
                attempt.StartedAtUtc,
                attempt.CompletedAtUtc))
            .ToListAsync(cancellationToken);

        return Results.Ok(attempts);
    }

    private static async Task LockCampaignAsync(
        NotificationDbContext database,
        Guid campaignId,
        CancellationToken cancellationToken)
    {
        if (!database.Database.IsRelational())
        {
            return;
        }

        var connection = database.Database.GetDbConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT 1 FROM \"Campaigns\" WHERE \"Id\" = @campaignId FOR UPDATE";
        command.Transaction = database.Database.CurrentTransaction?.GetDbTransaction();
        var parameter = command.CreateParameter();
        parameter.ParameterName = "campaignId";
        parameter.Value = campaignId;
        command.Parameters.Add(parameter);
        await command.ExecuteScalarAsync(cancellationToken);
    }
}
