using EventServiceWebApi.Application.Interfaces;
using EventServiceWebApi.Domain.Entities;
using EventServiceWebApi.Domain.Enums;
using EventServiceWebApi.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace EventServiceWebApi.Infrastructure.Repositories;

public class BookingRepository : IBookingRepository
{
    private readonly AppDbContext _db;

    public BookingRepository(AppDbContext db)
    {
        _db = db;
    }

    public Task<Booking?> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        return _db.Bookings.FirstOrDefaultAsync(b => b.Id == id, ct);
    }

    public async Task<IReadOnlyList<Booking>> GetPendingAsync(CancellationToken ct = default)
    {
        return await _db.Bookings.AsNoTracking()
            .Where(b => b.Status == BookingStatus.Pending)
            .OrderBy(b => b.CreatedAt)
            .ToListAsync(ct);
    }

    public async Task AddAsync(Booking newBooking, CancellationToken ct = default)
    {
        _db.Bookings.Add(newBooking);
        await _db.SaveChangesAsync(ct);
    }

    public async Task UpdateAsync(Booking updatedBooking, CancellationToken ct = default)
    {
        _db.Bookings.Update(updatedBooking);
        await _db.SaveChangesAsync(ct);
    }
}
