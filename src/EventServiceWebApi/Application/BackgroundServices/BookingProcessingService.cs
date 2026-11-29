using EventServiceWebApi.DataAccess;
using EventServiceWebApi.Models;
using Microsoft.EntityFrameworkCore;

namespace EventServiceWebApi.Application.BackgroundServices;

public class BookingProcessingService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<BookingProcessingService> _logger;

    private static readonly TimeSpan PollingInterval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ProcessingDelay = TimeSpan.FromSeconds(2);

    public BookingProcessingService(IServiceScopeFactory scopeFactory, ILogger<BookingProcessingService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                List<Guid> pendingBookingIds;

                using (var scope = _scopeFactory.CreateScope())
                {
                    var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                    pendingBookingIds = await context.Bookings
                        .AsNoTracking()
                        .Where(b => b.Status == BookingStatus.Pending)
                        .Select(b => b.Id)
                        .ToListAsync(stoppingToken);
                }
                _logger.LogDebug("Found pending bookings: {PendingBookingsCount}.", pendingBookingIds.Count);

                var tasks = pendingBookingIds.Select(b => ProcessBookingAsync(b, stoppingToken));
                await Task.WhenAll(tasks);

                await Task.Delay(PollingInterval, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error occurred during booking polling iteration.");
                await Task.Delay(PollingInterval, stoppingToken);
            }
        }
    }

    private async Task ProcessBookingAsync(Guid bookingId, CancellationToken stoppingToken)
    {
        _logger.LogInformation("Started processing booking {BookingId}.", bookingId);
        try
        {
            await Task.Delay(ProcessingDelay, stoppingToken);
            using (var scope = _scopeFactory.CreateScope())
            {
                var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                
                var booking = await context.Bookings.FindAsync([bookingId], stoppingToken);
                if (booking == null)
                {
                    _logger.LogWarning("Booking with id {BookingId} was not found.", bookingId);
                    return;
                }

                if (booking.Status != BookingStatus.Pending)
                {
                    _logger.LogWarning("Booking with id {BookingId} is not in status \"Pending\".", bookingId);
                    return;
                }

                var ev = await context.Events.FindAsync([booking.EventId], stoppingToken);
                if (ev == null)
                {
                    booking.Reject();
                    await context.SaveChangesAsync(stoppingToken);
                    _logger.LogWarning("Event with id {EventId} was not found. Booking with id {BookingId} was rejected.", booking.EventId, booking.Id);
                    return;
                }

                booking.Confirm();

                await context.SaveChangesAsync(stoppingToken);
                _logger.LogInformation("Booking with id {BookingId} was confirmed.", booking.Id);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error occurred while processing booking {BookingId}.", bookingId);
        }
    }

}
