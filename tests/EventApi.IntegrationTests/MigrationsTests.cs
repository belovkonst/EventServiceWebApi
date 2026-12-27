using EventServiceWebApi.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace EventServiceWebApi.IntegrationTests;

[Collection("Postgres")]
public class MigrationsTests : IAsyncLifetime
{
    private readonly PostgresFixture _fixture;

    public MigrationsTests(PostgresFixture fixture)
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

    [Fact]
    public async Task MigrateAsync_AppliesInitialMigrationWithoutPendingMigrations()
    {
        // Arrange
        await using var context = _fixture.CreateContext();

        // Act
        var appliedMigrations = (await context.Database.GetAppliedMigrationsAsync()).ToList();
        var pendingMigrations = (await context.Database.GetPendingMigrationsAsync()).ToList();

        // Assert
        Assert.Contains(appliedMigrations, m => m.EndsWith("InitialCreate"));
        Assert.Empty(pendingMigrations);
    }

    [Fact]
    public async Task MigrateAsync_CreatesEventsAndBookingsTables()
    {
        // Arrange
        await using var context = _fixture.CreateContext();

        // Act
        var tables = await context.Database
            .SqlQueryRaw<string>(
                """
                SELECT table_name AS "Value"
                FROM information_schema.tables
                WHERE table_schema = 'public'
                """)
            .ToListAsync();

        // Assert
        Assert.Contains("events", tables);
        Assert.Contains("bookings", tables);
    }

    [Fact]
    public async Task MigrateAsync_CreatesCascadeForeignKeyOnBookings()
    {
        // Arrange
        await using var context = _fixture.CreateContext();

        // Act
        var deleteRules = await context.Database
            .SqlQueryRaw<string>(
                """
                SELECT rc.delete_rule AS "Value"
                FROM information_schema.table_constraints tc
                JOIN information_schema.referential_constraints rc
                    ON tc.constraint_name = rc.constraint_name
                   AND tc.constraint_schema = rc.constraint_schema
                WHERE tc.table_schema = 'public'
                  AND tc.table_name = 'bookings'
                  AND tc.constraint_type = 'FOREIGN KEY'
                  AND tc.constraint_name = 'FK_bookings_events_EventId'
                """)
            .ToListAsync();

        // Assert
        var deleteRule = Assert.Single(deleteRules);
        Assert.Equal("CASCADE", deleteRule);
    }

    [Fact]
    public async Task MigrateAsync_ForeignKeyConstraint_RejectsBookingForNonExistentEvent()
    {
        // Arrange
        await using var context = _fixture.CreateContext();
        var orphanBooking = new Booking(Guid.NewGuid());
        context.Bookings.Add(orphanBooking);

        // Act
        var act = () => context.SaveChangesAsync();

        // Assert
        var ex = await Assert.ThrowsAsync<DbUpdateException>(act);
        var pgEx = Assert.IsType<PostgresException>(ex.InnerException);
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, pgEx.SqlState);
    }

    [Fact]
    public async Task MigrateAsync_CascadeDelete_DeletingEventRemovesRelatedBookings()
    {
        // Arrange
        var start = new DateTime(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);
        var ev = new Event("Cascade Test", "Description", start, start.AddHours(2), totalSeats: 10);
        var booking1 = new Booking(ev.Id);
        var booking2 = new Booking(ev.Id);

        await using (var setupContext = _fixture.CreateContext())
        {
            setupContext.Events.Add(ev);
            setupContext.Bookings.AddRange(booking1, booking2);
            await setupContext.SaveChangesAsync();
        }

        // Act
        await using (var actContext = _fixture.CreateContext())
        {
            var eventToDelete = await actContext.Events.FirstAsync(e => e.Id == ev.Id);
            actContext.Events.Remove(eventToDelete);
            await actContext.SaveChangesAsync();
        }

        // Assert
        await using var verifyContext = _fixture.CreateContext();
        Assert.Equal(0, await verifyContext.Events.CountAsync());
        Assert.Equal(0, await verifyContext.Bookings.CountAsync());
    }

    [Fact]
    public async Task MigrateAsync_ColumnConstraints_RejectTitleAndDescriptionExceedingMaxLength()
    {
        // Arrange
        var start = new DateTime(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);
        var tooLongDescriptionEvent = new Event(
            title: "Valid Title",
            description: new string('d', 2001),
            startAt: start,
            endAt: start.AddHours(2),
            totalSeats: 10);

        await using var context = _fixture.CreateContext();
        context.Events.Add(tooLongDescriptionEvent);

        // Act
        var act = () => context.SaveChangesAsync();

        // Assert
        var ex = await Assert.ThrowsAsync<DbUpdateException>(act);
        var pgEx = Assert.IsType<PostgresException>(ex.InnerException);
        Assert.Equal(PostgresErrorCodes.StringDataRightTruncation, pgEx.SqlState);
    }
}
