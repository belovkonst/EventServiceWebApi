using EventServiceWebApi.Application.DTOs.Bookings;
using EventServiceWebApi.Application.Exceptions;
using EventServiceWebApi.Application.Interfaces;
using EventServiceWebApi.DataAccess;
using EventServiceWebApi.Models;
using Microsoft.EntityFrameworkCore;

namespace EventServiceWebApi.Application.Services;

public class BookingService : IBookingService
{
    private static readonly SemaphoreSlim _bookingSemaphore = new(1, 1);
    private readonly AppDbContext _context;
    private readonly ILogger<BookingService> _logger;

    public BookingService(AppDbContext context, ILogger<BookingService> logger)
    {
        _context = context;
        _logger = logger;
    }

    public async Task<BookingDto> CreateBookingAsync(Guid eventId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        await _bookingSemaphore.WaitAsync(ct);

        try
        {
            var ev = await _context.Events.FindAsync([eventId], ct);
            if (ev == null)
                throw new KeyNotFoundException($"Event with id {eventId} was not found.");

            if (!ev.TryReserveSeats())
                throw new NoAvailableSeatsException();

            var newBooking = new Booking(eventId);
            _context.Bookings.Add(newBooking);
            
            await _context.SaveChangesAsync(ct);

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

        var booking = await _context.Bookings
            .AsNoTracking()
            .FirstOrDefaultAsync(b => b.Id == bookingId, ct);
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
