using AccessFlow.Domain;
using AccessFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AccessFlow.Worker;

public sealed partial class OfferExpiryWorker(
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    IConfiguration configuration,
    ILogger<OfferExpiryWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var intervalSeconds = Math.Clamp(configuration.GetValue("Worker:SweepIntervalSeconds", 60), 10, 3600);
        var interval = TimeSpan.FromSeconds(intervalSeconds);
        LogStarted(intervalSeconds);

        while (!stoppingToken.IsCancellationRequested)
        {
            await ExpireOffersAsync(stoppingToken);
            await Task.Delay(interval, timeProvider, stoppingToken);
        }
    }

    private async Task ExpireOffersAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AccessFlowDbContext>();
        var pending = await db.SlotOffers
            .Include(x => x.WaitlistEntry)
            .Where(x => x.Status == OfferStatus.Pending)
            .ToListAsync(cancellationToken);
        var now = timeProvider.GetUtcNow();
        var expired = pending.Where(x => x.ExpiresAtUtc <= now).ToList();

        foreach (var offer in expired)
        {
            offer.Status = OfferStatus.Expired;
            if (offer.WaitlistEntry is not null) offer.WaitlistEntry.Status = WaitlistStatus.Active;
        }

        if (expired.Count == 0) return;
        await db.SaveChangesAsync(cancellationToken);
        LogExpired(expired.Count);
    }

    [LoggerMessage(2001, LogLevel.Information, "Offer-expiry worker started with a {IntervalSeconds}-second sweep interval")]
    private partial void LogStarted(int intervalSeconds);

    [LoggerMessage(2002, LogLevel.Information, "Expired {OfferCount} waitlist offers and reactivated their queue entries")]
    private partial void LogExpired(int offerCount);
}
