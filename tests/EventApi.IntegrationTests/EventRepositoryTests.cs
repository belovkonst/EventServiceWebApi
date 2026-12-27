using EventServiceWebApi.Infrastructure.Repositories;
using EventServiceWebApi.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace EventServiceWebApi.IntegrationTests;

[Collection("Postgres")]
public class EventRepositoryTests : IAsyncLifetime
{
    private readonly PostgresFixture _fixture;

    public EventRepositoryTests(PostgresFixture fixture)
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

    #region GetAllAsync Tests

    [Fact]
    public async Task GetAllAsync_EmptyDatabase_ReturnsEmptyListAndZeroTotalCount()
    {
        // Arrange
        await using var context = _fixture.CreateContext();
        var repository = new EventRepository(context);

        // Act
        var (items, totalCount) = await repository.GetAllAsync(null, null, null, page: 1, pageSize: 10);

        // Assert
        Assert.Empty(items);
        Assert.Equal(0, totalCount);
    }

    [Fact]
    public async Task GetAllAsync_NoFilters_ReturnsAllEventsOrderedByStartAt()
    {
        // Arrange
        var baseDate = new DateTime(2026, 10, 1, 10, 0, 0, DateTimeKind.Utc);
        var evLater = GenerateEvent(title: "Later", startAt: baseDate.AddDays(2));
        var evEarlier = GenerateEvent(title: "Earlier", startAt: baseDate);
        var evMiddle = GenerateEvent(title: "Middle", startAt: baseDate.AddDays(1));

        await using (var setupContext = _fixture.CreateContext())
        {
            var setupRepo = new EventRepository(setupContext);
            await setupRepo.AddAsync(evLater);
            await setupRepo.AddAsync(evEarlier);
            await setupRepo.AddAsync(evMiddle);
        }

        await using var context = _fixture.CreateContext();
        var repository = new EventRepository(context);

        // Act
        var (items, totalCount) = await repository.GetAllAsync(null, null, null, page: 1, pageSize: 10);

        // Assert
        Assert.Equal(3, totalCount);
        Assert.Equal(["Earlier", "Middle", "Later"], items.Select(e => e.Title).ToArray());
    }

    [Fact]
    public async Task GetAllAsync_FilterByTitle_MatchesSubstringCaseInsensitive()
    {
        // Arrange
        var ev1 = GenerateEvent(title: "Matched 1");
        var ev2 = GenerateEvent(title: "MATCHED 2");
        var ev3 = GenerateEvent(title: "Wrong");

        await using (var setupContext = _fixture.CreateContext())
        {
            var setupRepo = new EventRepository(setupContext);
            await setupRepo.AddAsync(ev1);
            await setupRepo.AddAsync(ev2);
            await setupRepo.AddAsync(ev3);
        }

        await using var context = _fixture.CreateContext();
        var repository = new EventRepository(context);

        // Act
        var (items, totalCount) = await repository.GetAllAsync("matched", null, null, page: 1, pageSize: 10);

        // Assert
        Assert.Equal(2, totalCount);
        Assert.Equal(2, items.Count);
        Assert.Contains(items, e => e.Id == ev1.Id);
        Assert.Contains(items, e => e.Id == ev2.Id);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task GetAllAsync_FilterByEmptyOrWhitespaceTitle_ReturnsAllEvents(string? emptyTitle)
    {
        // Arrange
        var ev1 = GenerateEvent(title: "Event 1");
        var ev2 = GenerateEvent(title: "Event 2");

        await using (var setupContext = _fixture.CreateContext())
        {
            var setupRepo = new EventRepository(setupContext);
            await setupRepo.AddAsync(ev1);
            await setupRepo.AddAsync(ev2);
        }

        await using var context = _fixture.CreateContext();
        var repository = new EventRepository(context);

        // Act
        var (items, totalCount) = await repository.GetAllAsync(emptyTitle, null, null, page: 1, pageSize: 10);

        // Assert
        Assert.Equal(2, totalCount);
        Assert.Equal(2, items.Count);
    }

    [Fact]
    public async Task GetAllAsync_FilterByTitleNoMatches_ReturnsEmptyList()
    {
        // Arrange
        await using (var setupContext = _fixture.CreateContext())
        {
            var setupRepo = new EventRepository(setupContext);
            await setupRepo.AddAsync(GenerateEvent(title: "Wrong"));
        }

        await using var context = _fixture.CreateContext();
        var repository = new EventRepository(context);

        // Act
        var (items, totalCount) = await repository.GetAllAsync("matched", null, null, page: 1, pageSize: 10);

        // Assert
        Assert.Empty(items);
        Assert.Equal(0, totalCount);
    }

    [Fact]
    public async Task GetAllAsync_FilterByFrom_ReturnsEventsStartingOnOrAfterFrom()
    {
        // Arrange
        var ev1 = GenerateEvent(title: "Oct 1", startAt: new DateTime(2026, 10, 1, 10, 0, 0, DateTimeKind.Utc));
        var ev2 = GenerateEvent(title: "Oct 5", startAt: new DateTime(2026, 10, 5, 10, 0, 0, DateTimeKind.Utc));
        var ev3 = GenerateEvent(title: "Oct 10", startAt: new DateTime(2026, 10, 10, 10, 0, 0, DateTimeKind.Utc));

        await using (var setupContext = _fixture.CreateContext())
        {
            var setupRepo = new EventRepository(setupContext);
            await setupRepo.AddAsync(ev1);
            await setupRepo.AddAsync(ev2);
            await setupRepo.AddAsync(ev3);
        }

        var from = new DateTime(2026, 10, 5, 10, 0, 0, DateTimeKind.Utc);
        await using var context = _fixture.CreateContext();
        var repository = new EventRepository(context);

        // Act
        var (items, totalCount) = await repository.GetAllAsync(null, from: from, to: null, page: 1, pageSize: 10);

        // Assert
        Assert.Equal(2, totalCount);
        Assert.Equal([ev2.Id, ev3.Id], items.Select(e => e.Id).ToArray());
    }

    [Fact]
    public async Task GetAllAsync_FilterByTo_ReturnsEventsEndingOnOrBeforeTo()
    {
        // Arrange
        var ev1 = GenerateEvent(
            title: "Oct 1",
            startAt: new DateTime(2026, 10, 1, 10, 0, 0, DateTimeKind.Utc),
            endAt: new DateTime(2026, 10, 1, 12, 0, 0, DateTimeKind.Utc));
        var ev2 = GenerateEvent(
            title: "Oct 5 Boundary",
            startAt: new DateTime(2026, 10, 5, 10, 0, 0, DateTimeKind.Utc),
            endAt: new DateTime(2026, 10, 5, 12, 0, 0, DateTimeKind.Utc));
        var ev3 = GenerateEvent(
            title: "Oct 5 After",
            startAt: new DateTime(2026, 10, 5, 11, 0, 0, DateTimeKind.Utc),
            endAt: new DateTime(2026, 10, 5, 13, 0, 0, DateTimeKind.Utc));

        await using (var setupContext = _fixture.CreateContext())
        {
            var setupRepo = new EventRepository(setupContext);
            await setupRepo.AddAsync(ev1);
            await setupRepo.AddAsync(ev2);
            await setupRepo.AddAsync(ev3);
        }

        var to = new DateTime(2026, 10, 5, 12, 0, 0, DateTimeKind.Utc);
        await using var context = _fixture.CreateContext();
        var repository = new EventRepository(context);

        // Act
        var (items, totalCount) = await repository.GetAllAsync(null, from: null, to: to, page: 1, pageSize: 10);

        // Assert
        Assert.Equal(2, totalCount);
        Assert.Equal([ev1.Id, ev2.Id], items.Select(e => e.Id).ToArray());
    }

    [Fact]
    public async Task GetAllAsync_FilterByFromAndTo_ReturnsEventsWithinRange()
    {
        // Arrange
        var evBefore = GenerateEvent(title: "Before", startAt: new DateTime(2026, 10, 1, 10, 0, 0, DateTimeKind.Utc));
        var evInside = GenerateEvent(title: "Inside", startAt: new DateTime(2026, 10, 5, 10, 0, 0, DateTimeKind.Utc));
        var evAfter = GenerateEvent(title: "After", startAt: new DateTime(2026, 10, 10, 10, 0, 0, DateTimeKind.Utc));

        await using (var setupContext = _fixture.CreateContext())
        {
            var setupRepo = new EventRepository(setupContext);
            await setupRepo.AddAsync(evBefore);
            await setupRepo.AddAsync(evInside);
            await setupRepo.AddAsync(evAfter);
        }

        var from = new DateTime(2026, 10, 3, 0, 0, 0, DateTimeKind.Utc);
        var to = new DateTime(2026, 10, 7, 23, 59, 59, DateTimeKind.Utc);
        await using var context = _fixture.CreateContext();
        var repository = new EventRepository(context);

        // Act
        var (items, totalCount) = await repository.GetAllAsync(null, from: from, to: to, page: 1, pageSize: 10);

        // Assert
        Assert.Equal(1, totalCount);
        Assert.Single(items);
        Assert.Equal(evInside.Id, items[0].Id);
    }

    [Fact]
    public async Task GetAllAsync_CombinedFilters_ReturnsMatchingEvents()
    {
        // Arrange
        var evMatch = GenerateEvent(title: "DotNet Meetup", startAt: new DateTime(2026, 10, 5, 10, 0, 0, DateTimeKind.Utc));
        var evWrongTitle = GenerateEvent(title: "Java Meetup", startAt: new DateTime(2026, 10, 5, 10, 0, 0, DateTimeKind.Utc));
        var evWrongDate = GenerateEvent(title: "DotNet Conf", startAt: new DateTime(2026, 10, 20, 10, 0, 0, DateTimeKind.Utc));

        await using (var setupContext = _fixture.CreateContext())
        {
            var setupRepo = new EventRepository(setupContext);
            await setupRepo.AddAsync(evMatch);
            await setupRepo.AddAsync(evWrongTitle);
            await setupRepo.AddAsync(evWrongDate);
        }

        var from = new DateTime(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc);
        var to = new DateTime(2026, 10, 10, 23, 59, 59, DateTimeKind.Utc);
        await using var context = _fixture.CreateContext();
        var repository = new EventRepository(context);

        // Act
        var (items, totalCount) = await repository.GetAllAsync("dotnet", from: from, to: to, page: 1, pageSize: 10);

        // Assert
        Assert.Equal(1, totalCount);
        Assert.Single(items);
        Assert.Equal(evMatch.Id, items[0].Id);
    }

    [Fact]
    public async Task GetAllAsync_Pagination_ReturnsRequestedPagesAndCorrectTotalCount()
    {
        // Arrange
        var baseDate = new DateTime(2026, 10, 1, 10, 0, 0, DateTimeKind.Utc);
        await using (var setupContext = _fixture.CreateContext())
        {
            var setupRepo = new EventRepository(setupContext);
            for (int i = 1; i <= 5; i++)
            {
                await setupRepo.AddAsync(GenerateEvent(title: $"Event {i}", startAt: baseDate.AddDays(i)));
            }
        }

        await using var context = _fixture.CreateContext();
        var repository = new EventRepository(context);

        // Act
        var page1 = await repository.GetAllAsync(null, null, null, page: 1, pageSize: 2);
        var page2 = await repository.GetAllAsync(null, null, null, page: 2, pageSize: 2);
        var page3 = await repository.GetAllAsync(null, null, null, page: 3, pageSize: 2);
        var page4 = await repository.GetAllAsync(null, null, null, page: 4, pageSize: 2);

        // Assert
        Assert.Equal(5, page1.TotalCount);
        Assert.Equal(["Event 1", "Event 2"], page1.Items.Select(e => e.Title).ToArray());

        Assert.Equal(5, page2.TotalCount);
        Assert.Equal(["Event 3", "Event 4"], page2.Items.Select(e => e.Title).ToArray());

        Assert.Equal(5, page3.TotalCount);
        Assert.Equal(["Event 5"], page3.Items.Select(e => e.Title).ToArray());

        Assert.Equal(5, page4.TotalCount);
        Assert.Empty(page4.Items);
    }

    [Fact]
    public async Task GetAllAsync_PaginationWithFilter_TotalCountMatchesFilteredItems()
    {
        // Arrange
        var baseDate = new DateTime(2026, 10, 1, 10, 0, 0, DateTimeKind.Utc);
        await using (var setupContext = _fixture.CreateContext())
        {
            var setupRepo = new EventRepository(setupContext);
            await setupRepo.AddAsync(GenerateEvent(title: "C# Day 1", startAt: baseDate.AddDays(1)));
            await setupRepo.AddAsync(GenerateEvent(title: "Python Day 1", startAt: baseDate.AddDays(2)));
            await setupRepo.AddAsync(GenerateEvent(title: "C# Day 2", startAt: baseDate.AddDays(3)));
            await setupRepo.AddAsync(GenerateEvent(title: "Python Day 2", startAt: baseDate.AddDays(4)));
            await setupRepo.AddAsync(GenerateEvent(title: "C# Day 3", startAt: baseDate.AddDays(5)));
        }

        await using var context = _fixture.CreateContext();
        var repository = new EventRepository(context);

        // Act
        var (items, totalCount) = await repository.GetAllAsync("c#", null, null, page: 1, pageSize: 2);

        // Assert
        Assert.Equal(3, totalCount);
        Assert.Equal(["C# Day 1", "C# Day 2"], items.Select(e => e.Title).ToArray());
    }

    #endregion

    #region GetByIdAsync Tests
    [Fact]
    public async Task GetByIdAsync_NonExistentGuid_ShouldReturnNull()
    {
        // Arrange
        var nonExistentGuidId = Guid.NewGuid();
        await using var context = _fixture.CreateContext();
        var repository = new EventRepository(context);

        // Act
        var result = await repository.GetByIdAsync(nonExistentGuidId);

        // Assert
        Assert.Null(result);
    }
    #endregion

    #region AddAsync Tests
    [Fact]
    public async Task AddAsync_ReturnsEqualEvent()
    {
        // Arrange
        var newEvent = GenerateEvent();
        await using var context = _fixture.CreateContext();
        var repository = new EventRepository(context);

        // Act
        await repository.AddAsync(newEvent);

        // Assert
        await using var verifyContext = _fixture.CreateContext();
        var verifyRepository = new EventRepository(verifyContext);
        var foundEvent = await verifyRepository.GetByIdAsync(newEvent.Id);

        Assert.NotNull(foundEvent);
        Assert.Equal(newEvent.Id, foundEvent.Id);
        Assert.Equal(newEvent.Title, foundEvent.Title);
        Assert.Equal(newEvent.Description, foundEvent.Description);
        Assert.Equal(newEvent.StartAt, foundEvent.StartAt);
        Assert.Equal(newEvent.EndAt, foundEvent.EndAt);
        Assert.Equal(newEvent.TotalSeats, foundEvent.TotalSeats);
        Assert.Equal(newEvent.AvailableSeats, foundEvent.AvailableSeats);
    }

    [Fact]
    public async Task AddAsync_LongTitle_ShouldThrowDbUpdateException()
    {
        // Arrange
        var invalidEvent = GenerateEvent(title: new string('a', 201));
        await using var context = _fixture.CreateContext();
        var repository = new EventRepository(context);

        // Act
        var act = () => repository.AddAsync(invalidEvent);

        // Assert
        await Assert.ThrowsAsync<DbUpdateException>(act);
    }
    #endregion

    #region UpdateAsync Tests
    [Fact]
    public async Task UpdateAsync_CheckItUpdated()
    {
        // Arrange
        var newEvent = GenerateEvent();
        await using var context = _fixture.CreateContext();
        var repository = new EventRepository(context);
        await repository.AddAsync(newEvent);

        // Act
        var updatedTitle = newEvent.Title + "_updated";
        var updatedDescription = newEvent.Description + "_updated";
        var updateStartAt = newEvent.StartAt.AddDays(1);
        var updateEndAt = newEvent.EndAt.AddDays(1);
        const int reserveSeatsCount = 2;
        newEvent.Update(updatedTitle, updatedDescription, updateStartAt, updateEndAt);
        newEvent.TryReserveSeats(reserveSeatsCount);
        await repository.UpdateAsync(newEvent);

        // Assert
        await using var verifyContext = _fixture.CreateContext();
        var verifyRepository = new EventRepository(verifyContext);
        var foundEvent = await verifyRepository.GetByIdAsync(newEvent.Id);
        Assert.NotNull(foundEvent);
        Assert.Equal(newEvent.Id, foundEvent.Id);
        Assert.Equal(updatedTitle, foundEvent.Title);
        Assert.Equal(updatedDescription, foundEvent.Description);
        Assert.Equal(updateStartAt, foundEvent.StartAt);
        Assert.Equal(updateEndAt, foundEvent.EndAt);
        Assert.Equal(newEvent.TotalSeats, foundEvent.TotalSeats);
        Assert.Equal(newEvent.TotalSeats - reserveSeatsCount, foundEvent.AvailableSeats);
        Assert.Equal(1, await verifyContext.Events.CountAsync());
    }

    [Fact]
    public async Task UpdateAsync_NonExistentEvent_ShouldThrowDbUpdateConcurrencyException()
    {
        // Arrange
        var nonExistentEvent = GenerateEvent();
        await using var context = _fixture.CreateContext();
        var repository = new EventRepository(context);

        // Act
        var act = () => repository.UpdateAsync(nonExistentEvent);

        // Assert
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(act);
    }
    #endregion

    #region DeleteAsync Tests
    [Fact]
    public async Task DeleteAsync_SuccessDeleted()
    {
        // Arrange
        var ev1 = GenerateEvent(title: "Event 1");
        var ev2 = GenerateEvent(title: "Event 2");
        await using var context = _fixture.CreateContext();
        var repository = new EventRepository(context);
        await repository.AddAsync(ev1);
        await repository.AddAsync(ev2);

        // Act
        var deleted = await repository.DeleteAsync(ev1.Id);

        // Assert
        await using var verifyContext = _fixture.CreateContext();
        var verifyRepository = new EventRepository(verifyContext);
        var notfoundEvent = await verifyRepository.GetByIdAsync(ev1.Id);
        var foundEvent = await verifyRepository.GetByIdAsync(ev2.Id);
        Assert.True(deleted);
        Assert.Null(notfoundEvent);
        Assert.NotNull(foundEvent);
        Assert.Equal(ev2.Id, foundEvent.Id);
        Assert.Equal(1, await verifyContext.Events.CountAsync());
    }

    [Fact]
    public async Task DeleteAsync_NonExistentGuid_ReturnsFalse()
    {
        // Arrange
        var nonExistentGuidId = Guid.NewGuid();
        await using var context = _fixture.CreateContext();
        var repository = new EventRepository(context);

        // Act
        var deleted = await repository.DeleteAsync(nonExistentGuidId);

        // Assert
        Assert.False(deleted);
    }
    #endregion

    #region Test data helpers

    private static Event GenerateEvent(
        string title = "Title",
        string? description = "Description",
        DateTime? startAt = null,
        DateTime? endAt = null,
        int totalSeats = 10)
    {
        var start = startAt ?? new DateTime(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);
        return new Event(
            title: title,
            description: description,
            startAt: start,
            endAt: endAt ?? start.AddHours(2),
            totalSeats: totalSeats
        );
    }
    #endregion
}
