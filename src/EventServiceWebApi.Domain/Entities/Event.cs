namespace EventServiceWebApi.Domain.Entities;

public class Event
{
    public Guid Id { get; private init; }
    public string Title { get; private set; }
    public string? Description { get; private set; }
    public DateTime StartAt { get; private set; }
    public DateTime EndAt { get; private set; }
    public int TotalSeats { get; private set; }
    public int AvailableSeats { get; private set; }
    public ICollection<Booking> Bookings { get; private set; } = new List<Booking>();

    private Event()
    {
        Title = null!;
    }

    public Event(string title, string? description, DateTime startAt, DateTime endAt, int totalSeats, Guid? id = null)
    {
        ValidateDetails(title, startAt, endAt);

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(totalSeats);

        Id = id ?? Guid.NewGuid();
        Title = title;
        Description = description;
        StartAt = startAt;
        EndAt = endAt;
        TotalSeats = totalSeats;
        AvailableSeats = totalSeats;
    }

    public bool TryReserveSeats(int count = 1)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);

        if (AvailableSeats < count)
            return false;

        AvailableSeats -= count;
        return true;
    }

    public void ReleaseSeats(int count = 1)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);

        AvailableSeats = Math.Min(AvailableSeats + count, TotalSeats);
    }

    public void Update(string title, string? description, DateTime startAt, DateTime endAt)
    {
        ValidateDetails(title, startAt, endAt);

        Title = title;
        Description = description;
        StartAt = startAt;
        EndAt = endAt;
    }

    private static void ValidateDetails(string title, DateTime startAt, DateTime endAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);

        if (startAt >= endAt)
            throw new ArgumentOutOfRangeException(nameof(endAt), "End date must be greater than Start date.");
    }
}
