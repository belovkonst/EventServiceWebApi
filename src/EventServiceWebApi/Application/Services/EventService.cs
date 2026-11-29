using EventServiceWebApi.Application.DTOs.Common;
using EventServiceWebApi.Application.DTOs.Events;
using EventServiceWebApi.Application.Interfaces;
using EventServiceWebApi.DataAccess;
using EventServiceWebApi.Models;
using Microsoft.EntityFrameworkCore;
using System.ComponentModel.DataAnnotations;

namespace EventServiceWebApi.Application.Services;

public class EventService : IEventService
{
    private readonly AppDbContext _context;
    private readonly ILogger<EventService> _logger;

    public EventService(AppDbContext context, ILogger<EventService> logger)
    {
        _context = context;
        _logger = logger;
    }

    public async Task<PaginatedResultDto<EventDto>> GetAllAsync(EventQueryDto? query = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        query ??= new EventQueryDto();
        IQueryable<Event> allEvents = _context.Events.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(query.Title))
        {
            var title = query.Title.ToLower();
            allEvents = allEvents.Where(e => e.Title.ToLower().Contains(title));
        }

        if (query.From != null)
            allEvents = allEvents.Where(e => e.StartAt >= query.From.Value);

        if (query.To != null)
            allEvents = allEvents.Where(e => e.EndAt <= query.To.Value);

        var totalCount = await allEvents.CountAsync(ct);
        var events = await allEvents
            .OrderBy(e => e.StartAt)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .ToListAsync(ct);

        var eventsDtos = events.Select(MapToDto).ToList();
        var paginatedResult = new PaginatedResultDto<EventDto>(query.Page, query.PageSize, totalCount, eventsDtos);
        return paginatedResult;
    }

    public async Task<EventDto?> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        var ev = await _context.Events
            .AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == id, ct);
        if (ev == null)
            throw new KeyNotFoundException($"Event with id {id} was not found.");

        return MapToDto(ev);
    }

    public async Task<EventDto> CreateAsync(CreateEventDto dto, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        CheckCommonRequiredFields(dto);
        if (!dto.TotalSeats.HasValue)
            throw new ValidationException("Total seats is required.");

        var newEvent = new Event(
            dto.Title,
            dto.Description,
            dto.StartAt!.Value,
            dto.EndAt!.Value,
            dto.TotalSeats.Value
            );

        _context.Events.Add(newEvent);
        await _context.SaveChangesAsync(ct);


        _logger.LogInformation("Event with id {EventId} was created.", newEvent.Id);
        return MapToDto(newEvent);
    }

    public async Task<EventDto?> UpdateAsync(Guid id, UpdateEventDto dto, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        CheckCommonRequiredFields(dto);
        var existingEvent = await _context.Events.FindAsync([id], ct);
        if (existingEvent == null)
            throw new KeyNotFoundException($"Event with id {id} was not found.");

        existingEvent.Update(
            dto.Title,
            dto.Description,
            dto.StartAt!.Value,
            dto.EndAt!.Value
            );
        await _context.SaveChangesAsync(ct);

        _logger.LogInformation("Event with id {EventId} was updated.", id);
        return MapToDto(existingEvent);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        var existingEvent = await _context.Events.FindAsync([id], ct);
        if (existingEvent == null)
            throw new KeyNotFoundException($"Event with id {id} was not found.");

        _context.Events.Remove(existingEvent);
        await _context.SaveChangesAsync(ct);

        _logger.LogInformation("Event with id {EventId} was deleted.", id);
    }

    private static EventDto MapToDto(Event ev)
    {
        return new EventDto()
        {
            Id = ev.Id,
            Title = ev.Title,
            Description = ev.Description,
            StartAt = ev.StartAt,
            EndAt = ev.EndAt,
            TotalSeats = ev.TotalSeats,
            AvailableSeats = ev.AvailableSeats
        };
    }

    private static void CheckCommonRequiredFields(EventInputDto dto)
    {
        if (!dto.StartAt.HasValue)
            throw new ValidationException("Start date is required.");

        if (!dto.EndAt.HasValue)
            throw new ValidationException("End date is required.");
    }

}
