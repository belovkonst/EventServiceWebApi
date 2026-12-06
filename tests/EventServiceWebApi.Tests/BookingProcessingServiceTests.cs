using EventServiceWebApi.Application.BackgroundServices;
using EventServiceWebApi.Application.DTOs.Bookings;
using EventServiceWebApi.Application.Interfaces;
using EventServiceWebApi.Application.Services;
using EventServiceWebApi.DataAccess;
using EventServiceWebApi.DataAccess.Repositories;
using EventServiceWebApi.Models;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using System.Diagnostics;

namespace EventServiceWebApi.UnitTests;

public class BookingProcessingServiceTests : IDisposable
{
    private readonly ServiceProvider _serviceProvider;
    private readonly IServiceScopeFactory _scopeFactory;


    public BookingProcessingServiceTests()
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
        _scopeFactory = _serviceProvider.GetRequiredService<IServiceScopeFactory>();
    }

    public void Dispose()
    {
        _serviceProvider.Dispose();
    }

    [Fact]
    public async Task ExecuteAsync_ExistingEvent_ConfirmsPendingBooking()
    {
        // Arrange
        var ev = await CreateTestEventAsync(totalSeats: 5);
        var booking = await CreateTestBookingAsync(ev.Id);

        using var service = new BookingProcessingService(
            _scopeFactory,
            NullLogger<BookingProcessingService>.Instance);

        // Act
        await service.StartAsync(CancellationToken.None);
        var processed = await WaitUntilProcessedAsync(booking.Id, timeout: TimeSpan.FromSeconds(5));
        await service.StopAsync(CancellationToken.None);

        // Assert
        processed.Status.Should().Be(BookingStatus.Confirmed);
        processed.ProcessedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task ExecuteAsync_DeletedEvent_RejectsPendingBooking()
    {
        // Arrange
        var ev = await CreateTestEventAsync(totalSeats: 5);
        var booking = await CreateTestBookingAsync(ev.Id);
        using (var scope = _serviceProvider.CreateScope())
        {
            var eventService = scope.ServiceProvider.GetRequiredService<IEventService>();
            await eventService.DeleteAsync(ev.Id);
        }

        using var service = new BookingProcessingService(
            _scopeFactory,
            NullLogger<BookingProcessingService>.Instance);

        // Act
        await service.StartAsync(CancellationToken.None);
        var processed = await WaitUntilProcessedAsync(booking.Id, timeout: TimeSpan.FromSeconds(5));
        await service.StopAsync(CancellationToken.None);

        // Assert
        processed.Status.Should().Be(BookingStatus.Rejected);
        processed.ProcessedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task ExecuteAsync_MultiplePendingBookings_ProcessesInParallel()
    {
        // Arrange
        const int bookingsCount = 5;
        var ev = await CreateTestEventAsync(totalSeats: bookingsCount);
        var bookingIds = new List<Guid>();
        for (var i = 0; i < bookingsCount; i++)
        {
            var booking = await CreateTestBookingAsync(ev.Id);
            bookingIds.Add(booking.Id);
        }

        using var service = new BookingProcessingService(
            _scopeFactory,
            NullLogger<BookingProcessingService>.Instance);

        // Act
        var sw = Stopwatch.StartNew();
        await service.StartAsync(CancellationToken.None);

        var processedBookings = new List<BookingDto>();
        foreach (var id in bookingIds)
            processedBookings.Add(await WaitUntilProcessedAsync(id, timeout: TimeSpan.FromSeconds(5)));

        sw.Stop();
        await service.StopAsync(CancellationToken.None);

        // Assert - sequential execution would take >= 10s (5 * 2s), parallel takes ~2s
        sw.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(6));
        processedBookings.Select(b => b.Status)
            .Should().AllBeEquivalentTo(BookingStatus.Confirmed);
    }

    [Fact]
    public async Task StopAsync_CancelledDuringProcessingDelay_StopsGracefully()
    {
        // Arrange
        var ev = await CreateTestEventAsync(totalSeats: 2);
        var booking = await CreateTestBookingAsync(ev.Id);

        using var service = new BookingProcessingService(
            _scopeFactory,
            NullLogger<BookingProcessingService>.Instance);

        // Act
        await service.StartAsync(CancellationToken.None);
        await Task.Delay(100);
        var act = () => service.StopAsync(CancellationToken.None);

        // Assert
        await act.Should().NotThrowAsync();
        var current = await GetBookingAsync(booking.Id);
        current.Status.Should().Be(BookingStatus.Pending);
    }

    #region Helpers
    private async Task<Event> CreateTestEventAsync(int totalSeats = 10)
    {
        var start = DateTime.UtcNow.AddDays(1);
        var ev = new Event("Test Event", "Description", start, start.AddHours(2), totalSeats);

        using var scope = _serviceProvider.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        context.Events.Add(ev);
        await context.SaveChangesAsync();
        return ev;
    }

    private async Task<BookingDto> CreateTestBookingAsync(Guid eventId)
    {
        using var scope = _serviceProvider.CreateScope();
        var bookingService = scope.ServiceProvider.GetRequiredService<IBookingService>();
        return await bookingService.CreateBookingAsync(eventId);
    }

    private async Task<BookingDto> GetBookingAsync(Guid bookingId)
    {
        using var scope = _serviceProvider.CreateScope();
        var bookingService = scope.ServiceProvider.GetRequiredService<IBookingService>();
        return await bookingService.GetBookingByIdAsync(bookingId);
    }

    private async Task<BookingDto> WaitUntilProcessedAsync(Guid bookingId, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            var booking = await GetBookingAsync(bookingId);
            if (booking.Status != BookingStatus.Pending)
                return booking;

            await Task.Delay(50);
        }

        throw new TimeoutException($"Booking {bookingId} was not processed within {timeout}.");
    }
    #endregion
}
