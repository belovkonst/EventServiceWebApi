using EventServiceWebApi.Application.DTOs.Common;
using EventServiceWebApi.Application.DTOs.Events;
using EventServiceWebApi.Application.Interfaces;
using EventServiceWebApi.Domain.Entities;
using EventServiceWebApi.Domain.Exceptions;
using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Logging;

namespace EventServiceWebApi.Application.Services;

public class EventService : IEventService
{
    private readonly IEventRepository _eventRepository;
    private readonly ILogger<EventService> _logger;

    public EventService(IEventRepository eventRepository, ILogger<EventService> logger)
    {
        _eventRepository = eventRepository;
        _logger = logger;
    }

    public async Task<PaginatedResultDto<EventDto>> GetAllAsync(EventQueryDto? query = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        query ??= new EventQueryDto();
        var result = await _eventRepository.GetAllAsync(
            query.Title,
            query.From,
            query.To,
            query.Page,
            query.PageSize,
            ct);

        var totalCount = result.TotalCount;
        var eventsDtos = result.Items.Select(MapToDto).ToList();
        var paginatedResult = new PaginatedResultDto<EventDto>(query.Page, query.PageSize, totalCount, eventsDtos);
        return paginatedResult;
    }

    public async Task<EventDto?> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        var ev = await _eventRepository.GetByIdAsync(id, ct);
        if (ev == null)
            throw new EntityNotFoundException(nameof(Event), id);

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

        await _eventRepository.AddAsync(newEvent, ct);

        _logger.LogInformation("Event with id {EventId} was created.", newEvent.Id);
        return MapToDto(newEvent);
    }

    public async Task<EventDto?> UpdateAsync(Guid id, UpdateEventDto dto, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        CheckCommonRequiredFields(dto);
        var existingEvent = await _eventRepository.GetByIdAsync(id, ct);
        if (existingEvent == null)
            throw new EntityNotFoundException(nameof(Event), id);

        existingEvent.Update(
            dto.Title,
            dto.Description,
            dto.StartAt!.Value,
            dto.EndAt!.Value
            );
        await _eventRepository.UpdateAsync(existingEvent, ct);

        _logger.LogInformation("Event with id {EventId} was updated.", id);
        return MapToDto(existingEvent);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        var deleted = await _eventRepository.DeleteAsync(id, ct);
        if (!deleted)
            throw new EntityNotFoundException(nameof(Event), id);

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
