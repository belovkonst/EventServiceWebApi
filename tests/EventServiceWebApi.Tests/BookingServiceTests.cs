using EventServiceWebApi.Application.DTOs.Bookings;
using EventServiceWebApi.Application.DTOs.Events;
using EventServiceWebApi.Application.Interfaces;
using EventServiceWebApi.Application.Services;
using EventServiceWebApi.Domain.Enums;
using EventServiceWebApi.Domain.Exceptions;
using EventServiceWebApi.Infrastructure;
using EventServiceWebApi.Infrastructure.Repositories;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Collections.Concurrent;

namespace EventServiceWebApi.UnitTests;

public class BookingServiceTests : IDisposable
{
    private readonly ServiceProvider _serviceProvider;
    private readonly IServiceScope _scope;
    private readonly AppDbContext _context;
    private readonly IEventService _eventService;
    private readonly IBookingService _bookingService;


    public BookingServiceTests()
    {
        var dbName = Guid.NewGuid().ToString();
        var services = new ServiceCollection();

        services.AddDbContext<AppDbContext>(options =>
        options.UseInMemoryDatabase(dbName));
        services.AddLogging();
        services.AddScoped<IEventService, EventService>();
        services.AddScoped<IBookingService, BookingService>();
        services.AddScoped<IEventRepository, EventRepository>();
        services.AddScoped<IBookingRepository, BookingRepository>();

        _serviceProvider = services.BuildServiceProvider();
        _scope = _serviceProvider.CreateScope();

        _context = _scope.ServiceProvider.GetRequiredService<AppDbContext>();
        _eventService = _scope.ServiceProvider.GetRequiredService<IEventService>();
        _bookingService = _scope.ServiceProvider.GetRequiredService<IBookingService>();
    }

    public void Dispose()
    {
        _scope.Dispose();
        _serviceProvider.Dispose();
    }

    #region CreateBookingAsync Tests
    [Fact]
    public async Task CreateBookingAsync_ExistingEvent_ReturnsBookingWithPendingStatus()
    {
        // Arrange
        var ev = await CreateTestEventAsync();
        // Act
        var booking = await _bookingService.CreateBookingAsync(ev.Id);
        // Assert
        booking.Should().NotBeNull();
        booking.Id.Should().NotBeEmpty();
        booking.EventId.Should().Be(ev.Id);
        booking.Status.Should().Be(BookingStatus.Pending);
        booking.CreatedAt.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromSeconds(5));
        booking.ProcessedAt.Should().BeNull();
    }

    [Fact]
    public async Task CreateBookingAsync_MultipleBookingsForSameEvent_ReturnsUniqueIds()
    {
        // Arrange
        var ev = await CreateTestEventAsync();
        // Act
        var booking1 = await _bookingService.CreateBookingAsync(ev.Id);
        var booking2 = await _bookingService.CreateBookingAsync(ev.Id);
        var booking3 = await _bookingService.CreateBookingAsync(ev.Id);
        // Assert
        new[] { booking1.Id, booking2.Id, booking3.Id }
            .Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public async Task CreateBookingAsync_NonExistentEvent_ShouldThrowEntityNotFoundException()
    {
        // Arrange
        var nonExistentEventId = Guid.NewGuid();
        // Act
        var act = () => _bookingService.CreateBookingAsync(nonExistentEventId);
        // Assert
        await act.Should().ThrowAsync<EntityNotFoundException>()
            .WithMessage($"Event with id {nonExistentEventId} was not found.");
    }

    [Fact]
    public async Task CreateBookingAsync_DeletedEvent_ShouldThrowEntityNotFoundException()
    {
        // Arrange
        var ev = await CreateTestEventAsync();
        await _eventService.DeleteAsync(ev.Id);
        // Act
        var act = () => _bookingService.CreateBookingAsync(ev.Id);
        // Assert
        await act.Should().ThrowAsync<EntityNotFoundException>()
            .WithMessage($"Event with id {ev.Id} was not found.");
    }
    #endregion

    #region CheckSeats Tests
    [Fact]
    public async Task CreateBookingAsync_ValidEvent_DecreasesAvailableSeatsAfterEachBooking()
    {
        // Arrange
        var ev = await CreateTestEventAsync(totalSeats: 5);

        // Act
        await _bookingService.CreateBookingAsync(ev.Id);
        var seatsAfterFirst = (await _eventService.GetByIdAsync(ev.Id))!.AvailableSeats;

        await _bookingService.CreateBookingAsync(ev.Id);
        var seatsAfterSecond = (await _eventService.GetByIdAsync(ev.Id))!.AvailableSeats;

        // Assert
        seatsAfterFirst.Should().Be(4);
        seatsAfterSecond.Should().Be(3);
    }

    [Fact]
    public async Task CreateBookingAsync_UpToTotalSeatsLimit_AllSucceedWithUniqueIds()
    {
        // Arrange
        const int totalSeats = 3;
        var ev = await CreateTestEventAsync(totalSeats: totalSeats);

        // Act
        var booking1 = await _bookingService.CreateBookingAsync(ev.Id);
        var booking2 = await _bookingService.CreateBookingAsync(ev.Id);
        var booking3 = await _bookingService.CreateBookingAsync(ev.Id);

        // Assert
        new[] { booking1.Id, booking2.Id, booking3.Id }
            .Should().OnlyHaveUniqueItems();
        (await _eventService.GetByIdAsync(ev.Id))!.AvailableSeats.Should().Be(0);
    }

    [Fact]
    public async Task CreateBookingAsync_WhenNoSeatsAvailable_ShouldThrowNoAvailableSeatsException()
    {
        // Arrange
        var ev = await CreateTestEventAsync(totalSeats: 2);
        await _bookingService.CreateBookingAsync(ev.Id);
        await _bookingService.CreateBookingAsync(ev.Id);

        // Act
        var act = () => _bookingService.CreateBookingAsync(ev.Id);

        // Assert
        await act.Should().ThrowAsync<NoAvailableSeatsException>()
            .WithMessage("No available seats for this event.");
        (await _eventService.GetByIdAsync(ev.Id))!.AvailableSeats.Should().Be(0);
    }

    [Fact]
    public async Task RejectBooking_AndReleaseSeats_RestoresAvailableSeats()
    {
        // Arrange
        var ev = await CreateTestEventAsync(totalSeats: 2);
        var created = await _bookingService.CreateBookingAsync(ev.Id);
        var bookingEntity = (await _context.Bookings.FindAsync(created.Id))!;
        var eventEntity = (await _context.Events.FindAsync(ev.Id))!;

        eventEntity.AvailableSeats.Should().Be(1);

        // Act
        bookingEntity.Reject();
        eventEntity.ReleaseSeats();
        await _context.SaveChangesAsync();

        // Assert
        var foundBooking = await _bookingService.GetBookingByIdAsync(created.Id);
        foundBooking.Status.Should().Be(BookingStatus.Rejected);
        foundBooking.ProcessedAt.Should().NotBeNull();
        (await _eventService.GetByIdAsync(ev.Id))!.AvailableSeats.Should().Be(2);
    }

    [Fact]
    public async Task CreateBookingAsync_AfterRejectAndReleaseSeats_CanBookReleasedSeat()
    {
        // Arrange
        var ev = await CreateTestEventAsync(totalSeats: 1);
        var firstBooking = await _bookingService.CreateBookingAsync(ev.Id);
        var bookingEntity = (await _context.Bookings.FindAsync(firstBooking.Id))!;
        var eventEntity = (await _context.Events.FindAsync(ev.Id))!;

        bookingEntity.Reject();
        eventEntity.ReleaseSeats();
        await _context.SaveChangesAsync();

        // Act
        var secondBooking = await _bookingService.CreateBookingAsync(ev.Id);

        // Assert
        secondBooking.Should().NotBeNull();
        secondBooking.Id.Should().NotBe(firstBooking.Id);
        secondBooking.EventId.Should().Be(ev.Id);
        secondBooking.Status.Should().Be(BookingStatus.Pending);
        (await _eventService.GetByIdAsync(ev.Id))!.AvailableSeats.Should().Be(0);
    }
    #endregion

    #region Concurrency Tests
    [Fact]
    public async Task CreateBookingAsync_ConcurrentRequestsExceedingCapacity_PreventsOverbooking()
    {
        // Arrange
        const int totalSeats = 5;
        const int concurrentRequests = 20;
        var ev = await CreateTestEventAsync(totalSeats: totalSeats);

        var successfulBookings = new ConcurrentBag<BookingDto>();
        var noSeatsExceptions = new ConcurrentBag<NoAvailableSeatsException>();

        // Act
        var tasks = Enumerable.Range(0, concurrentRequests)
            .Select(_ => Task.Run(async () =>
            {
                using var scope = _serviceProvider.CreateScope();
                var bookingService = scope.ServiceProvider.GetRequiredService<IBookingService>();
                try
                {
                    var booking = await bookingService.CreateBookingAsync(ev.Id);
                    successfulBookings.Add(booking);
                }
                catch (NoAvailableSeatsException ex)
                {
                    noSeatsExceptions.Add(ex);
                }
            }));

        await Task.WhenAll(tasks);

        // Assert
        using var assertScope = _serviceProvider.CreateScope();
        var eventService = assertScope.ServiceProvider.GetRequiredService<IEventService>();
        successfulBookings.Should().HaveCount(totalSeats);
        successfulBookings.Select(b => b.Id).Should().OnlyHaveUniqueItems();
        noSeatsExceptions.Should().HaveCount(concurrentRequests - totalSeats);
        (await eventService.GetByIdAsync(ev.Id))!.AvailableSeats.Should().Be(0);
    }

    [Fact]
    public async Task CreateBookingAsync_ConcurrentRequestsMatchingCapacity_ReturnsUniqueIds()
    {
        // Arrange
        const int totalSeats = 10;
        var ev = await CreateTestEventAsync(totalSeats: totalSeats);

        // Act
        var tasks = Enumerable.Range(0, totalSeats)
            .Select(_ => Task.Run(async () =>
            {
                using var scope = _serviceProvider.CreateScope();
                var bookingService = scope.ServiceProvider.GetRequiredService<IBookingService>();
                return await bookingService.CreateBookingAsync(ev.Id);
            }));

        var bookings = await Task.WhenAll(tasks);

        // Assert
        using var assertScope = _serviceProvider.CreateScope();
        var eventService = assertScope.ServiceProvider.GetRequiredService<IEventService>();
        bookings.Should().HaveCount(totalSeats);
        bookings.Select(b => b.Id).Should().OnlyHaveUniqueItems();
        (await eventService.GetByIdAsync(ev.Id))!.AvailableSeats.Should().Be(0);
    }
    #endregion

    #region GetBookingByIdAsync Tests
    [Fact]
    public async Task GetBookingByIdAsync_ExistingBooking_ReturnsCorrectBookingInfo()
    {
        // Arrange
        var ev = await CreateTestEventAsync();
        var created = await _bookingService.CreateBookingAsync(ev.Id);
        // Act
        var found = await _bookingService.GetBookingByIdAsync(created.Id);
        // Assert
        found.Should().NotBeNull();
        found.Should().BeEquivalentTo(created);
    }

    [Fact]
    public async Task GetBookingByIdAsync_AfterConfirm_ReflectsConfirmedStatus()
    {
        // Arrange
        var ev = await CreateTestEventAsync();
        var created = await _bookingService.CreateBookingAsync(ev.Id);
        var entity = (await _context.Bookings.FindAsync(created.Id))!;
        // Act
        entity.Confirm();
        await _context.SaveChangesAsync();
        var found = await _bookingService.GetBookingByIdAsync(created.Id);

        // Assert
        found.Status.Should().Be(BookingStatus.Confirmed);
        found.ProcessedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task GetBookingByIdAsync_AfterReject_ReflectsRejectedStatus()
    {
        // Arrange
        var ev = await CreateTestEventAsync();
        var created = await _bookingService.CreateBookingAsync(ev.Id);
        var entity = (await _context.Bookings.FindAsync(created.Id))!;
        // Act
        entity.Reject();
        await _context.SaveChangesAsync();
        var found = await _bookingService.GetBookingByIdAsync(created.Id);

        // Assert
        found.Status.Should().Be(BookingStatus.Rejected);
        found.ProcessedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task GetBookingByIdAsync_NonExistentId_ShouldThrowEntityNotFoundException()
    {
        // Arrange
        var nonExistentBookingId = Guid.NewGuid();
        // Act
        var act = () => _bookingService.GetBookingByIdAsync(nonExistentBookingId);
        // Assert
        await act.Should().ThrowAsync<EntityNotFoundException>()
            .WithMessage($"Booking with id {nonExistentBookingId} was not found.");
    }
    #endregion

    #region Helpers
    private Task<EventDto> CreateTestEventAsync(int totalSeats = 10)
    {
        var start = DateTime.UtcNow.AddDays(1);
        var dto = new CreateEventDto
        {
            Title = "Test Event",
            Description = "Test Description",
            StartAt = start,
            EndAt = start.AddHours(2),
            TotalSeats = totalSeats
        };
        return _eventService.CreateAsync(dto);
    }
    #endregion
}
