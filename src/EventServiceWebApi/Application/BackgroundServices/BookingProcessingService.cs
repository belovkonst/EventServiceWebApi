using EventServiceWebApi.Application.Interfaces;
using EventServiceWebApi.Models;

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
                IReadOnlyList<Booking> pendingBookings;

                using (var scope = _scopeFactory.CreateScope())
                {
                    var bookingRepository = scope.ServiceProvider.GetRequiredService<IBookingRepository>();
                    pendingBookings = await bookingRepository.GetPendingAsync(stoppingToken);                        
                }
                _logger.LogDebug("Found pending bookings: {PendingBookingsCount}.", pendingBookings.Count);

                var tasks = pendingBookings.Select(b => ProcessBookingAsync(b.Id, stoppingToken));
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
                var bookingRepository = scope.ServiceProvider.GetRequiredService<IBookingRepository>();

                var booking = await bookingRepository.GetByIdAsync(bookingId, stoppingToken);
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

                var eventRepository = scope.ServiceProvider.GetRequiredService<IEventRepository>();
                var ev = await eventRepository.GetByIdAsync(booking.EventId, stoppingToken);
                if (ev == null)
                {
                    booking.Reject();
                    await bookingRepository.UpdateAsync(booking, stoppingToken);
                    _logger.LogWarning("Event with id {EventId} was not found. Booking with id {BookingId} was rejected.", booking.EventId, booking.Id);
                    return;
                }

                booking.Confirm();
                await bookingRepository.UpdateAsync(booking, stoppingToken);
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
