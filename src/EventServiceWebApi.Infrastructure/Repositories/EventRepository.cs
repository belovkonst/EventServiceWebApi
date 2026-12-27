using EventServiceWebApi.Application.Interfaces;
using EventServiceWebApi.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace EventServiceWebApi.Infrastructure.Repositories;

public class EventRepository : IEventRepository
{
    private readonly AppDbContext _db;

    public EventRepository(AppDbContext db)
    {
        _db = db;
    }

    public async Task<(IReadOnlyList<Event> Items, int TotalCount)> GetAllAsync(string? title, DateTime? from, DateTime? to, int page, int pageSize, CancellationToken ct = default)
    {
        var allEvents = _db.Events.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(title))
        {
            var lowerTitle = title.ToLower();
            allEvents = allEvents.Where(e => e.Title.ToLower().Contains(lowerTitle));
        }
        if (from.HasValue)
        {
            allEvents = allEvents.Where(e => e.StartAt >= from.Value);
        }

        if (to.HasValue)
        {
            allEvents = allEvents.Where(e => e.EndAt <= to.Value);
        }

        var totalCount = await allEvents.CountAsync(ct);
        if (totalCount == 0)
            return ([], 0);

        var events = await allEvents
            .OrderBy(e => e.StartAt).ThenBy(e => e.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        return (events, totalCount);
    }

    public Task<Event?> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        return _db.Events.FirstOrDefaultAsync(e => e.Id == id, ct);
    }

    public async Task AddAsync(Event newEvent, CancellationToken ct = default)
    {
        _db.Events.Add(newEvent);
        await _db.SaveChangesAsync(ct);
    }

    public async Task UpdateAsync(Event updatedEvent, CancellationToken ct = default)
    {
        _db.Events.Update(updatedEvent);
        await _db.SaveChangesAsync(ct);
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var deleteEvent = await _db.Events.FirstOrDefaultAsync(e => e.Id == id, ct);
        if (deleteEvent == null)
            return false;

        _db.Events.Remove(deleteEvent);
        await _db.SaveChangesAsync(ct);
        return true;
    }
}
