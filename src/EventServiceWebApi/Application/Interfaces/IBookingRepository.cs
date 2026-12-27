using EventServiceWebApi.Domain.Entities;

namespace EventServiceWebApi.Application.Interfaces;

public interface IBookingRepository
{
    Task<Booking?> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<Booking>> GetPendingAsync(CancellationToken ct = default);
    Task AddAsync(Booking newBooking, CancellationToken ct = default);
    Task UpdateAsync(Booking updatedBooking, CancellationToken ct = default);
}
