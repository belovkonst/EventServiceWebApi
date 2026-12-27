using EventServiceWebApi.Domain.Entities;
using FluentAssertions;

namespace EventServiceWebApi.UnitTests;

public class EventTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void TryReserveSeats_NonPositiveSeatsCount_ShouldThrowArgumentOutOfRangeException(int wrongSeatsCount)
    {
        // Arrange
        var ev = CreateTestEvent();

        // Act
        var act = () => ev.TryReserveSeats(wrongSeatsCount);

        // Assert
        act.Should().Throw<ArgumentOutOfRangeException>()
            .WithParameterName("count");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void ReleaseSeats_NonPositiveSeatsCount_ShouldThrowArgumentOutOfRangeException(int wrongSeatsCount)
    {
        // Arrange
        var ev = CreateTestEvent();

        // Act
        var act = () => ev.ReleaseSeats(wrongSeatsCount);

        // Assert
        act.Should().Throw<ArgumentOutOfRangeException>()
            .WithParameterName("count");
    }

    #region Helpers
    private static Event CreateTestEvent(int totalSeats = 10)
    {
        var start = DateTime.UtcNow.AddDays(1);
        var ev = new Event
        (
            "Test Event",
            "Test Description",
            start,
            start.AddHours(2),
            totalSeats
        );
        return ev;
    }
    #endregion
}
