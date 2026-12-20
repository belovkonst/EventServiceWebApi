using EventServiceWebApi.Application.DTOs.Common;
using EventServiceWebApi.Application.DTOs.Events;
using EventServiceWebApi.Application.Interfaces;
using Microsoft.AspNetCore.Mvc;

namespace EventServiceWebApi.Presentation.Controllers;

/// <summary>
/// API endpoints for managing scheduled events.
/// </summary>
[ApiController]
[Route("events")]
public class EventsController : ControllerBase
{
    private readonly IEventService _eventService;

    public EventsController(IEventService eventService)
    {
        _eventService = eventService;
    }

    /// <summary>
    /// Retrieves a collection of all registered events.
    /// </summary>
    /// <param name="query">Events filtration parameters.</param>
    /// <param name="ct">Cancellation token to abort the request.</param>
    /// <returns>A paginated list of event details.</returns>
    /// <response code="200">The collection of events was successfully retrieved.</response>
    /// <response code="400">The query payload is invalid.</response>
    [HttpGet]
    [ProducesResponseType(typeof(PaginatedResultDto<EventDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<PaginatedResultDto<EventDto>>> GetAll([FromQuery] EventQueryDto query, CancellationToken ct)
    {
        var events = await _eventService.GetAllAsync(query, ct);
        return Ok(events);
    }

    /// <summary>
    /// Retrieves a specific event by its unique identifier.
    /// </summary>
    /// <param name="id">The unique identifier (GUID) of the event.</param>
    /// <param name="ct">Cancellation token to abort the request.</param>
    /// <returns>The event details if found.</returns>
    /// <response code="200">Event found and returned successfully.</response>
    /// <response code="404">Event with the specified identifier was not found.</response>
    [HttpGet]
    [Route("{id:guid}")]
    [ProducesResponseType(typeof(EventDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<EventDto>> GetById(Guid id, CancellationToken ct)
    {
        var ev = await _eventService.GetByIdAsync(id, ct);
        return Ok(ev);
    }

    /// <summary>
    /// Creates a new event.
    /// </summary>
    /// <param name="dto">The payload containing new event details.</param>
    /// <param name="ct">Cancellation token to abort the request.</param>
    /// <returns>The newly created event details along with its generated identifier.</returns>
    /// <response code="201">Event created successfully. Location header contains the URI to the created resource.</response>
    /// <response code="400">The provided payload is invalid (missing required fields or StartAt is greater than/equal to EndAt).</response>
    [HttpPost]
    [ProducesResponseType(typeof(EventDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<EventDto>> Create([FromBody] CreateEventDto dto, CancellationToken ct)
    {
        var ev = await _eventService.CreateAsync(dto, ct);
        return CreatedAtAction(nameof(GetById), new { id = ev.Id }, ev);
    }

    /// <summary>
    /// Updates an existing event by its unique identifier.
    /// </summary>
    /// <param name="id">The unique identifier (GUID) of the event to update.</param>
    /// <param name="dto">The payload containing updated event details.</param>
    /// <param name="ct">Cancellation token to abort the request.</param>
    /// <returns>The updated event details.</returns>
    /// <response code="200">Event updated successfully.</response>
    /// <response code="400">The provided payload is invalid (validation rules violated).</response>
    /// <response code="404">Event with the specified identifier was not found.</response>
    [HttpPut]
    [Route("{id:guid}")]
    [ProducesResponseType(typeof(EventDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]    
    public async Task<ActionResult<EventDto>> UpdateById(Guid id, [FromBody] UpdateEventDto dto, CancellationToken ct)
    {
        var ev = await _eventService.UpdateAsync(id, dto, ct);
        return Ok(ev);
    }


    /// <summary>
    /// Deletes an existing event by its unique identifier.
    /// </summary>
    /// <param name="id">The unique identifier (GUID) of the event to delete.</param>
    /// <param name="ct">Cancellation token to abort the request.</param>
    /// <returns>No content on success.</returns>
    /// <response code="204">Event deleted successfully.</response>
    /// <response code="404">Event with the specified identifier was not found.</response>
    [HttpDelete]
    [Route("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult> DeleteById(Guid id, CancellationToken ct)
    {
        await _eventService.DeleteAsync(id, ct);
        return NoContent();
    }
}
