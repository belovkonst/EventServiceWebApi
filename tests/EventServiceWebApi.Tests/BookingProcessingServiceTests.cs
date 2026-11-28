using EventServiceWebApi.Application.BackgroundServices;
using EventServiceWebApi.Application.Interfaces;
using EventServiceWebApi.Application.Repositories;
using EventServiceWebApi.Application.Services;
using EventServiceWebApi.Models;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using System.Diagnostics;

namespace EventServiceWebApi.Tests;

public class BookingProcessingServiceTests
{
    private readonly EventRepository _eventRepository;
    private readonly BookingRepository _bookingRepository;
    private readonly BookingService _bookingService;


    public BookingProcessingServiceTests()
    {
        _eventRepository = new EventRepository();
        _bookingRepository = new BookingRepository();
        _bookingService = new BookingService(_bookingRepository, _eventRepository, NullLogger<BookingService>.Instance);
    }

    [Fact]
    public async Task ExecuteAsync_ExistingEvent_ConfirmsPendingBooking()
    {
        // Arrange
        var ev = CreateTestEvent(totalSeats: 5);
        var booking = await _bookingService.CreateBookingAsync(ev.Id);

        using var service = new BookingProcessingService(
            _eventRepository,
            _bookingRepository,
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
        var ev = CreateTestEvent(totalSeats: 5);
        var booking = await _bookingService.CreateBookingAsync(ev.Id);
        _eventRepository.TryRemove(ev.Id);

        using var service = new BookingProcessingService(
            _eventRepository,
            _bookingRepository,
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
        var ev = CreateTestEvent(totalSeats: bookingsCount);
        var bookingIds = new List<Guid>();
        for (var i = 0; i < bookingsCount; i++)
        {
            var booking = await _bookingService.CreateBookingAsync(ev.Id);
            bookingIds.Add(booking.Id);
        }

        using var service = new BookingProcessingService(
            _eventRepository,
            _bookingRepository,
            NullLogger<BookingProcessingService>.Instance);

        // Act
        var sw = Stopwatch.StartNew();
        await service.StartAsync(CancellationToken.None);

        foreach (var id in bookingIds)
            await WaitUntilProcessedAsync(id, timeout: TimeSpan.FromSeconds(5));

        sw.Stop();
        await service.StopAsync(CancellationToken.None);

        // Assert - sequential execution would take >= 10s (5 * 2s), parallel takes ~2s
        sw.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(6));
        bookingIds.Select(id => _bookingRepository.GetById(id)!.Status)
            .Should().AllBeEquivalentTo(BookingStatus.Confirmed);
    }

    [Fact]
    public async Task ExecuteAsync_UnexpectedErrorDuringConfirm_RejectsAndReleasesSeat()
    {
        // Arrange
        var ev = CreateTestEvent(totalSeats: 3);
        var booking = await _bookingService.CreateBookingAsync(ev.Id);
        _eventRepository.GetById(ev.Id)!.AvailableSeats.Should().Be(2);

        // Wrapper throws exception when trying Confirm, but passes Reject in catch
        var failingBookingRepo = new FailOnConfirmBookingRepository(_bookingRepository);

        using var service = new BookingProcessingService(
            _eventRepository,
            failingBookingRepo,
            NullLogger<BookingProcessingService>.Instance);

        // Act
        await service.StartAsync(CancellationToken.None);
        var processed = await WaitUntilProcessedAsync(booking.Id, timeout: TimeSpan.FromSeconds(5));
        await service.StopAsync(CancellationToken.None);

        // Assert
        processed.Status.Should().Be(BookingStatus.Rejected);
        processed.ProcessedAt.Should().NotBeNull();
        _eventRepository.GetById(ev.Id)!.AvailableSeats.Should().Be(3);
    }

    [Fact]
    public async Task StopAsync_CancelledDuringProcessingDelay_StopsGracefully()
    {
        // Arrange
        var ev = CreateTestEvent(totalSeats: 2);
        var booking = await _bookingService.CreateBookingAsync(ev.Id);

        using var service = new BookingProcessingService(
            _eventRepository,
            _bookingRepository,
            NullLogger<BookingProcessingService>.Instance);

        // Act
        await service.StartAsync(CancellationToken.None);
        await Task.Delay(100);
        var act = () => service.StopAsync(CancellationToken.None);

        // Assert
        await act.Should().NotThrowAsync();
        _bookingRepository.GetById(booking.Id)!.Status.Should().Be(BookingStatus.Pending);
    }

    #region Helpers
    private Event CreateTestEvent(int totalSeats = 10)
    {
        var start = DateTime.UtcNow.AddDays(1);
        var ev = new Event("Test Event", "Description", start, start.AddHours(2), totalSeats);
        _eventRepository.TryAdd(ev);
        return ev;
    }

    private async Task<Booking> WaitUntilProcessedAsync(Guid bookingId, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            var booking = _bookingRepository.GetById(bookingId)!;
            if (booking.Status != BookingStatus.Pending)
                return booking;

            await Task.Delay(50);
        }

        throw new TimeoutException($"Booking {bookingId} was not processed within {timeout}.");
    }

    private sealed class FailOnConfirmBookingRepository(IBookingRepository inner) : IBookingRepository
    {
        public bool TryAdd(Booking booking) => inner.TryAdd(booking);
        public Booking? GetById(Guid id) => inner.GetById(id);
        public IReadOnlyCollection<Booking> GetPending() => inner.GetPending();

        public void Update(Booking booking)
        {
            if (booking.Status == BookingStatus.Confirmed)
                throw new InvalidOperationException("Simulated storage error.");

            inner.Update(booking);
        }
    }
    #endregion
}
