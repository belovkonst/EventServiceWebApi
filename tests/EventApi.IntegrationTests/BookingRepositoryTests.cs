using EventServiceWebApi.Infrastructure.Repositories;
using EventServiceWebApi.Domain.Entities;
using EventServiceWebApi.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace EventServiceWebApi.IntegrationTests;

[Collection("Postgres")]
public class BookingRepositoryTests : IAsyncLifetime
{
    private readonly PostgresFixture _fixture;

    public BookingRepositoryTests(PostgresFixture fixture)
    {
        _fixture = fixture;
    }

    public Task InitializeAsync()
    {
        return _fixture.ResetDatabaseAsync();
    }

    public Task DisposeAsync()
    {
        return Task.CompletedTask;
    }

    #region AddAsync Tests
    [Fact]
    public async Task CreateBookingAsync_ExistingEvent_ReturnsBookingWithPendingStatus()
    {
        // Arrange
        var ev = await CreateTestEventAsync();
        await using var context = _fixture.CreateContext();
        var repository = new BookingRepository(context);
        var newBooking = CreateTestBooking(ev.Id);

        // Act
        await repository.AddAsync(newBooking);

        // Assert
        await using var verifyContext = _fixture.CreateContext();
        var verifyRepository = new BookingRepository(verifyContext);
        var foundBooking = await verifyRepository.GetByIdAsync(newBooking.Id);

        Assert.NotNull(foundBooking);
        Assert.Equal(newBooking.Id, foundBooking.Id);
        Assert.Equal(ev.Id, foundBooking.EventId);
        Assert.Equal(BookingStatus.Pending, foundBooking.Status);
        Assert.Equal(newBooking.CreatedAt, foundBooking.CreatedAt, TimeSpan.FromMilliseconds(1));
        Assert.Null(foundBooking.ProcessedAt);
    }

    [Fact]
    public async Task CreateBookingAsync_NonExistentEvent_ShouldThrowDbUpdateException()
    {
        // Arrange
        var nonExistentEventId = Guid.NewGuid();
        await using var context = _fixture.CreateContext();
        var repository = new BookingRepository(context);
        var newBooking = CreateTestBooking(nonExistentEventId);

        // Act
        var act = () => repository.AddAsync(newBooking);

        // Assert
        var ex = await Assert.ThrowsAsync<DbUpdateException>(act);
        var pgEx = Assert.IsType<PostgresException>(ex.InnerException);
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, pgEx.SqlState);
    }
    #endregion

    #region GetByIdAsync Tests
    [Fact]
    public async Task GetBookingByIdAsync_ExistingBooking_ReturnsCorrectBookingInfo()
    {
        // Arrange
        var ev = await CreateTestEventAsync();
        await using var context = _fixture.CreateContext();
        var repository = new BookingRepository(context);
        var newBooking = CreateTestBooking(ev.Id);
        await repository.AddAsync(newBooking);

        // Act
        await using var verifyContext = _fixture.CreateContext();
        var verifyRepository = new BookingRepository(verifyContext);
        var foundBooking = await verifyRepository.GetByIdAsync(newBooking.Id);

        // Assert
        Assert.NotNull(foundBooking);
        Assert.Equal(newBooking.Id, foundBooking.Id);
        Assert.Equal(newBooking.EventId, foundBooking.EventId);
        Assert.Equal(newBooking.Status, foundBooking.Status);
        Assert.Equal(newBooking.CreatedAt, foundBooking.CreatedAt, TimeSpan.FromMilliseconds(1));
    }

    [Fact]
    public async Task GetByIdAsync_NonExistentId_ShouldReturnNull()
    {
        // Arrange
        var nonExistentBookingId = Guid.NewGuid();
        await using var context = _fixture.CreateContext();
        var repository = new BookingRepository(context);

        // Act
        var foundBooking = await repository.GetByIdAsync(nonExistentBookingId);

        // Assert
        Assert.Null(foundBooking);
    }
    #endregion

    #region UpdateAsync Tests

    [Fact]
    public async Task UpdateAsync_AfterConfirm_ReflectsConfirmedStatus()
    {
        // Arrange
        var ev = await CreateTestEventAsync();
        await using var context = _fixture.CreateContext();
        var repository = new BookingRepository(context);
        var newBooking = CreateTestBooking(ev.Id);
        await repository.AddAsync(newBooking);

        await using var actContext = _fixture.CreateContext();
        var actRepository = new BookingRepository(actContext);
        var actBooking = (await actRepository.GetByIdAsync(newBooking.Id))!;

        // Act
        actBooking.Confirm();
        await actRepository.UpdateAsync(actBooking);

        // Assert
        await using var verifyContext = _fixture.CreateContext();
        var verifyRepository = new BookingRepository(verifyContext);
        var foundBooking = await verifyRepository.GetByIdAsync(newBooking.Id);
        Assert.NotNull(foundBooking);
        Assert.Equal(BookingStatus.Confirmed, foundBooking.Status);
        Assert.NotNull(foundBooking.ProcessedAt);
    }

    [Fact]
    public async Task UpdateAsync_AfterReject_ReflectsRejectedStatus()
    {
        // Arrange
        var ev = await CreateTestEventAsync();
        await using var context = _fixture.CreateContext();
        var repository = new BookingRepository(context);
        var newBooking = CreateTestBooking(ev.Id);
        await repository.AddAsync(newBooking);

        await using var actContext = _fixture.CreateContext();
        var actRepository = new BookingRepository(actContext);
        var actBooking = (await actRepository.GetByIdAsync(newBooking.Id))!;

        // Act
        actBooking.Reject();
        await actRepository.UpdateAsync(actBooking);

        // Assert
        await using var verifyContext = _fixture.CreateContext();
        var verifyRepository = new BookingRepository(verifyContext);
        var foundBooking = await verifyRepository.GetByIdAsync(newBooking.Id);
        Assert.NotNull(foundBooking);
        Assert.Equal(BookingStatus.Rejected, foundBooking.Status);
        Assert.NotNull(foundBooking.ProcessedAt);
    }

    [Fact]
    public async Task UpdateAsync_NonExistentBooking_ShouldThrowDbUpdateConcurrencyException()
    {
        // Arrange
        var ev = await CreateTestEventAsync();
        await using var context = _fixture.CreateContext();
        var repository = new BookingRepository(context);
        var nonExistentBooking = CreateTestBooking(ev.Id);
        nonExistentBooking.Confirm();

        // Act
        var act = () => repository.UpdateAsync(nonExistentBooking);

        // Assert
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(act);
    }
    #endregion

    #region GetPendingAsync Tests
    [Fact]
    public async Task GetPendingAsync_EmptyDb_ReturnsEmptyList()
    {
        // Arrange
        await using var context = _fixture.CreateContext();
        var repository = new BookingRepository(context);

        // Act
        var pendingBookings = await repository.GetPendingAsync();

        // Assert
        Assert.NotNull(pendingBookings);
        Assert.Empty(pendingBookings);
    }

    [Fact]
    public async Task GetPendingAsync_OneUnProcessedBooking_ReturnsOneBooking()
    {
        // Arrange
        var ev = await CreateTestEventAsync();
        await using var context = _fixture.CreateContext();
        var repository = new BookingRepository(context);
        var pendingBooking = CreateTestBooking(ev.Id);
        await repository.AddAsync(pendingBooking);

        var confirmedBooking = CreateTestBooking(ev.Id);
        await repository.AddAsync(confirmedBooking);
        confirmedBooking.Confirm();
        await repository.UpdateAsync(confirmedBooking);

        var rejectedBooking = CreateTestBooking(ev.Id);
        await repository.AddAsync(rejectedBooking);
        rejectedBooking.Reject();
        await repository.UpdateAsync(rejectedBooking);

        // Act
        await using var verifyContext = _fixture.CreateContext();
        var verifyRepository = new BookingRepository(verifyContext);
        var pendingBookings = await verifyRepository.GetPendingAsync();

        // Assert
        var foundBooking = Assert.Single(pendingBookings);
        Assert.Equal(pendingBooking.Id, foundBooking.Id);
        Assert.Equal(BookingStatus.Pending, foundBooking.Status);
    }
    [Fact]
    public async Task GetPendingAsync_TwoUnProcessedBooking_ReturnsMoreThanOneBooking()
    {
        // Arrange
        var ev = await CreateTestEventAsync();
        await using var context = _fixture.CreateContext();
        var repository = new BookingRepository(context);
        var pendingBooking1 = CreateTestBooking(ev.Id);
        await repository.AddAsync(pendingBooking1);

        var pendingBooking2 = CreateTestBooking(ev.Id);
        await repository.AddAsync(pendingBooking2);

        var confirmedBooking = CreateTestBooking(ev.Id);
        await repository.AddAsync(confirmedBooking);
        confirmedBooking.Confirm();
        await repository.UpdateAsync(confirmedBooking);

        var rejectedBooking = CreateTestBooking(ev.Id);
        await repository.AddAsync(rejectedBooking);
        rejectedBooking.Reject();
        await repository.UpdateAsync(rejectedBooking);

        // Act
        await using var verifyContext = _fixture.CreateContext();
        var verifyRepository = new BookingRepository(verifyContext);
        var pendingBookings = await verifyRepository.GetPendingAsync();

        // Assert
        Assert.NotEmpty(pendingBookings);
        Assert.Equal(2, pendingBookings.Count);
        Assert.All(pendingBookings, b => Assert.Equal(BookingStatus.Pending, b.Status));
        Assert.Contains(pendingBookings, b => b.Id == pendingBooking1.Id);
        Assert.Contains(pendingBookings, b => b.Id == pendingBooking2.Id);
        Assert.DoesNotContain(pendingBookings, b => b.Id == confirmedBooking.Id);
        Assert.DoesNotContain(pendingBookings, b => b.Id == rejectedBooking.Id);
    }
    #endregion

    #region Helpers
    private async Task<Event> CreateTestEventAsync(string title = "Test Event", int totalSeats = 10)
    {
        var start = DateTime.UtcNow.AddDays(1);
        var ev = new Event(
            title: title,
            description: "Test Description",
            startAt: start,
            endAt: start.AddHours(2),
            totalSeats: totalSeats);

        await using var context = _fixture.CreateContext();
        context.Events.Add(ev);
        await context.SaveChangesAsync();

        return ev;
    }

    private Booking CreateTestBooking(Guid eventId)
    {
        return new Booking(eventId);
    }
    #endregion
}
