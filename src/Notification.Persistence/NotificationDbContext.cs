using Microsoft.EntityFrameworkCore;
using Notification.Persistence.Domain;

namespace Notification.Persistence;

public sealed class NotificationDbContext(DbContextOptions<NotificationDbContext> options)
    : DbContext(options)
{
    public DbSet<Campaign> Campaigns => Set<Campaign>();

    public DbSet<Delivery> Deliveries => Set<Delivery>();

    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    public DbSet<DeliveryAttempt> DeliveryAttempts => Set<DeliveryAttempt>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Campaign>(entity =>
        {
            entity.HasKey(campaign => campaign.Id);
            entity.Property(campaign => campaign.Name).HasMaxLength(200).IsRequired();
            entity.Property(campaign => campaign.Subject).HasMaxLength(300).IsRequired();
            entity.Property(campaign => campaign.Body).IsRequired();
            entity.Property(campaign => campaign.Status).HasConversion<string>().HasMaxLength(32);
            entity.HasIndex(campaign => campaign.CreatedAtUtc);
        });

        modelBuilder.Entity<Delivery>(entity =>
        {
            entity.HasKey(delivery => delivery.Id);
            entity.Property(delivery => delivery.RecipientEmail).HasMaxLength(320).IsRequired();
            entity.Property(delivery => delivery.RecipientName).HasMaxLength(200);
            entity.Property(delivery => delivery.Status).HasConversion<string>().HasMaxLength(32);
            entity.Property(delivery => delivery.LastError).HasMaxLength(2000);
            entity.HasIndex(delivery => new { delivery.CampaignId, delivery.Status });
            entity.HasIndex(delivery => delivery.UpdatedAtUtc);
            entity.HasOne(delivery => delivery.Campaign)
                .WithMany(campaign => campaign.Deliveries)
                .HasForeignKey(delivery => delivery.CampaignId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<OutboxMessage>(entity =>
        {
            entity.HasKey(message => message.Id);
            entity.HasIndex(message => new { message.PublishedAtUtc, message.CreatedAtUtc });
            entity.HasOne<Delivery>()
                .WithMany()
                .HasForeignKey(message => message.DeliveryId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<DeliveryAttempt>(entity =>
        {
            entity.HasKey(attempt => attempt.Id);
            entity.Property(attempt => attempt.Status).HasConversion<string>().HasMaxLength(32);
            entity.Property(attempt => attempt.Error).HasMaxLength(2000);
            entity.HasIndex(attempt => new { attempt.DeliveryId, attempt.AttemptNumber }).IsUnique();
            entity.HasOne(attempt => attempt.Delivery)
                .WithMany(delivery => delivery.Attempts)
                .HasForeignKey(attempt => attempt.DeliveryId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
}
