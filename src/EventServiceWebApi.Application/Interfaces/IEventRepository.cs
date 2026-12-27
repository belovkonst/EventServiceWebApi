using EventServiceWebApi.Domain.Entities;

namespace EventServiceWebApi.Application.Interfaces;

public interface IEventRepository
{
    Task<(IReadOnlyList<Event> Items, int TotalCount)> GetAllAsync(string? title, DateTime? from, DateTime? to, int page, int pageSize, CancellationToken ct = default);
    Task<Event?> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task AddAsync(Event newEvent, CancellationToken ct = default);
    Task UpdateAsync(Event updatedEvent, CancellationToken ct = default);
    Task<bool> DeleteAsync(Guid id, CancellationToken ct = default);
}
