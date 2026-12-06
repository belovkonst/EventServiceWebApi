using EventServiceWebApi.Application.DTOs.Bookings;
using EventServiceWebApi.Application.Exceptions;
using EventServiceWebApi.Application.Interfaces;
using EventServiceWebApi.Models;

namespace EventServiceWebApi.Application.Services;

public class BookingService : IBookingService
{
    private static readonly SemaphoreSlim _bookingSemaphore = new(1, 1);
    private readonly IBookingRepository _bookingRepository;
    private readonly IEventRepository _eventRepository;
    private readonly ILogger<BookingService> _logger;

    public BookingService(IBookingRepository bookingRepository, IEventRepository eventRepository, ILogger<BookingService> logger)
    {
        _bookingRepository = bookingRepository;
        _eventRepository = eventRepository;
        _logger = logger;
    }

    public async Task<BookingDto> CreateBookingAsync(Guid eventId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        await _bookingSemaphore.WaitAsync(ct);

        try
        {
            var ev = await _eventRepository.GetByIdAsync(eventId, ct);
            if (ev == null)
                throw new KeyNotFoundException($"Event with id {eventId} was not found.");

            if (!ev.TryReserveSeats())
                throw new NoAvailableSeatsException();

            await _eventRepository.UpdateAsync(ev, ct);
            
            var newBooking = new Booking(eventId);
            await _bookingRepository.AddAsync(newBooking, ct);

            _logger.LogInformation("Booking with id {BookingId} was created.", newBooking.Id);
            return MapToDto(newBooking);
        }
        finally
        {
            _bookingSemaphore.Release();
        }
    }

    public async Task<BookingDto> GetBookingByIdAsync(Guid bookingId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        var booking = await _bookingRepository.GetByIdAsync(bookingId, ct);
        if (booking == null)
            throw new KeyNotFoundException($"Booking with id {bookingId} was not found.");

        return MapToDto(booking);
    }

    private static BookingDto MapToDto(Booking booking)
    {
        return new BookingDto()
        {
            Id = booking.Id,
            EventId = booking.EventId,
            Status = booking.Status,
            CreatedAt = booking.CreatedAt,
            ProcessedAt = booking.ProcessedAt
        };
    }
}
