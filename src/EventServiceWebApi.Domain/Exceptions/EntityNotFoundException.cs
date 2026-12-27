namespace EventServiceWebApi.Domain.Exceptions;

public class EntityNotFoundException : Exception
{
    private const string DefaultMessage = "Entity was not found.";

    public EntityNotFoundException() : base(DefaultMessage)
    {
    }

    public EntityNotFoundException(string message) : base(message)
    {
    }

    public EntityNotFoundException(string entityName, object id) : base($"{entityName} with id {id} was not found.")
    {
    }

    public EntityNotFoundException(string message, Exception innerException) : base(message, innerException)
    {
    }
}
