# Event Service Web API
A RESTful Web API built with ASP.NET Core and Entity Framework Core (PostgreSQL) for scheduling and managing events. The service provides endpoints to create, retrieve, update, and delete events with date validation.

## Architecture

The solution follows **Clean Architecture** principles and is split into four separate projects (assemblies) with dependencies strictly pointing inward:

```text
EventServiceWebApi/
├── src/
│   ├── EventServiceWebApi.Domain/          # Core domain entities, enums, domain exceptions (no external dependencies)
│   ├── EventServiceWebApi.Application/     # Business logic (services), DTOs, port interfaces, background processing
│   ├── EventServiceWebApi.Infrastructure/  # EF Core DbContext, configurations, migrations, repository implementations
│   └── EventServiceWebApi/                 # Presentation layer: thin controllers, global exception middleware, DI composition root
└── tests/
    ├── EventServiceWebApi.Tests/           # Unit tests (references Domain, Application, Infrastructure)
    └── EventApi.IntegrationTests/          # Integration tests with PostgreSQL Testcontainers (references Domain, Infrastructure)
```

### Layer Responsibilities & Dependencies

```text
Presentation (EventServiceWebApi)
   ├──▶ Application ──▶ Domain
   └──▶ Infrastructure ──▶ Application, Domain
```

* **`EventServiceWebApi.Domain`** — Contains domain entities (`Event`, `Booking`), `BookingStatus` enum, and domain exceptions (`EntityNotFoundException`, `NoAvailableSeatsException`). Has **no dependencies** on other projects or external frameworks.
* **`EventServiceWebApi.Application`** — Contains application services (`EventService`, `BookingService`), background worker (`BookingProcessingService`), DTOs, and port interfaces (`IEventRepository`, `IBookingRepository`, `IEventService`, `IBookingService`). Depends **only on `Domain`** and has no direct reference to `Infrastructure`.
* **`EventServiceWebApi.Infrastructure`** — Implements application ports (`EventRepository`, `BookingRepository`), configures EF Core (`AppDbContext`, Fluent API entity configurations, PostgreSQL migrations), and exposes `AddInfrastructure(...)` and `ApplyMigrations()` extension methods. Depends on `Application` and `Domain`.
* **`EventServiceWebApi` (Presentation)** — Thin ASP.NET Core Web API layer containing HTTP controllers (`EventsController`, `BookingsController`), `GlobalExceptionHandlingMiddleware` (mapping domain exceptions to RFC 7807 Problem Details), Swagger setup, and the DI composition root in `Program.cs` (`AddInfrastructure` + `AddApplication`). Depends on `Application` and `Infrastructure`.

## Endpoints

Base path: `/events`

* `GET /events` — Retrieve events (supports optional filtering)
* `GET /events/{id}` — Retrieve an event by ID
* `POST /events` — Create a new event (`totalSeats` is required and must be greater than `0`)
* `PUT /events/{id}` — Update an existing event by ID (preserves current `availableSeats`)
* `DELETE /events/{id}` — Delete an event by ID
* `POST /events/{id}/book` — Create a booking for an event (returns `202 Accepted` with `Location` header, `404 Not Found` if the event does not exist, or `409 Conflict` if no seats are available)

Base path: `/bookings`

* `GET /bookings/{id}` — Retrieve current booking status and details by ID

### `Event` Model

| Property | Type | Required | Description |
| :--- | :--- | :--- | :--- |
| `Id` | `Guid` | Yes | Unique identifier of the event. |
| `Title` | `string` | Yes | Title of the event (1–200 characters). |
| `Description` | `string?` | No | Optional description (up to 2000 characters). |
| `StartAt` | `DateTime` | Yes | Event start date and time (UTC). |
| `EndAt` | `DateTime` | Yes | Event end date and time (UTC). Must be greater than `StartAt`. |
| `TotalSeats` | `int` | Yes | Total seat capacity of the event. Required on creation and must be greater than `0`. |
| `AvailableSeats` | `int` | Yes | Remaining available seats. Equal to `TotalSeats` upon creation; decremented on booking and restored on seat release. |

### Event Query Parameters (`GET /events`)

The `GET /events` endpoint supports optional query parameters for filtering and paginating results. When multiple parameters are provided, they are combined using a logical **AND**.

| Parameter | Type | Required | Description | Example |
| :--- | :--- | :--- | :--- | :--- |
| `title` | `string` | No | Case-insensitive substring search in event title. | `?title=conference` |
| `from` | `DateTime` (ISO 8601) | No | Filters events starting on or after the specified date/time (UTC). | `?from=2026-10-01T00:00:00Z` |
| `to` | `DateTime` (ISO 8601) | No | Filters events ending on or before the specified date/time (UTC). | `?to=2026-10-31T23:59:59Z` |
| `page` | `int` | `1` | Page number (must be greater than 0). | `?page=2` |
| `pageSize` | `int` | `10` | Number of items per page (between 1 and 100). | `?pageSize=20` |

#### Validation Rules:
* The `title` filter must not exceed 200 characters.
* If both `from` and `to` are provided, `from` must be earlier than or equal to `to`. Otherwise, the API returns `400 Bad Request`.
* `page` must be >= 1.
* `pageSize` must be between 1 and 100.

#### Example Requests:
* Search by title:  
  `GET /events?title=meetup`
* Events within a specific date range:  
  `GET /events?from=2026-10-01T00:00:00Z&to=2026-10-15T23:59:59Z`
* Combined filtering:  
  `GET /events?title=dev&from=2026-10-10T00:00:00Z&to=2026-10-25T23:59:59Z`

> Detailed specifications of endpoints, request/response models, and status codes are available via the interactive **Swagger UI** (`/swagger`).

## Booking & Background Processing
### `Booking` Model
| Property | Type | Required | Description |
| :--- | :--- | :--- | :--- |
| `Id` | `Guid` | Yes | Unique identifier of the booking. |
| `EventId` | `Guid` | Yes | Identifier of the booked event. |
| `Status` | `BookingStatus` | Yes | Current status of the booking (`Pending`, `Confirmed`, `Rejected`). |
| `CreatedAt` | `DateTime` | Yes | Date and time when the booking was created (UTC). |
| `ProcessedAt` | `DateTime?` | No | Date and time when the booking was processed (UTC). |
### Booking Statuses (`BookingStatus`)
* `Pending` — Booking has been created and is awaiting processing.
* `Confirmed` — Booking has been confirmed.
* `Rejected` — Booking has been rejected.
### Persistence & Concurrency
Events and bookings are persisted in **PostgreSQL** via **Entity Framework Core** (`AppDbContext` with Fluent API configurations in `EventServiceWebApi.Infrastructure/Configurations`). Data access is abstracted behind port interfaces (`IEventRepository`, `IBookingRepository` in `EventServiceWebApi.Application/Interfaces`) and implemented in `EventServiceWebApi.Infrastructure/Repositories`, so application services interact with the database exclusively through interfaces. To prevent overbooking and ensure thread-safe database access under concurrent requests:

* **`static SemaphoreSlim(1, 1)` in `BookingService.CreateBookingAsync`** — Serializes the critical section across concurrent `Scoped` service instances: fetch event via `IEventRepository.GetByIdAsync()` → check & reserve seat (`TryReserveSeats()`) → persist updated event via `IEventRepository.UpdateAsync()` → save new `Booking` via `IBookingRepository.AddAsync()`. The semaphore is released in a `finally` block.
* **Lock-free reads with `AsNoTracking()`** — Read queries (`EventRepository.GetAllAsync`, `BookingRepository.GetPendingAsync`) use `AsNoTracking()` and do not acquire the semaphore.
* **Scoped service lifetimes** — `EventService`, `BookingService`, `EventRepository`, and `BookingRepository` are registered as `Scoped` in DI alongside `AppDbContext`.

### Background Processing
Bookings are processed asynchronously and in parallel by `BookingProcessingService` (`BackgroundService`):
1. Every `PollingInterval` (5 seconds), the service opens a short-lived DI scope via `IServiceScopeFactory`, resolves `IBookingRepository`, queries all `Pending` bookings via `GetPendingAsync()`, and disposes the scope.
2. All pending booking IDs are launched in parallel using `Task.WhenAll`.
3. For each booking ID, `ProcessBookingAsync` logs the start of processing, awaits `ProcessingDelay` (2 seconds), and then opens a dedicated DI scope resolving `IBookingRepository`:
   * Loads the booking via `IBookingRepository.GetByIdAsync()` and verifies that it still exists (bookings for deleted events are removed automatically via `ON DELETE CASCADE`) and has Pending status.
   * Сonfirms the booking (`booking.Confirm()`, setting `ProcessedAt`) and persists via `IBookingRepository.UpdateAsync()`.
   * Unexpected errors during processing are logged without stopping the background worker.

### Overbooking Scenario Example
1. **Create an event with 3 seats:**
   `POST /events`
   ```json
   {
     "title": "Backend Meetup",
     "description": "Concurrency & thread safety in ASP.NET Core",
     "startAt": "2026-12-01T10:00:00Z",
     "endAt": "2026-12-01T12:00:00Z",
     "totalSeats": 3
   }
   ```
   Returns `201 Created` with `"totalSeats": 3, "availableSeats": 3`.

2. **Create 3 bookings for the event:**
   Send `POST /events/{eventId}/book` three times. Each request returns `202 Accepted` with header `Location: /bookings/{bookingId}` and payload:
   ```json
   {
     "id": "232af52e-b74a-4500-8881-112d6d5ff1d0",
     "eventId": "daac104b-5573-4125-ad1b-7532ed35b452",
     "status": "Pending",
     "createdAt": "2026-11-22T14:13:55.5768138Z",
     "processedAt": null
   }
   ```
   After the 3rd booking, `GET /events/{eventId}` shows `"availableSeats": 0`.

3. **Attempt a 4th booking (overbooking protection):**
   `POST /events/{eventId}/book` returns `409 Conflict` (`application/problem+json`):
   ```json
   {
     "type": "https://tools.ietf.org/html/rfc9110#section-15.5.10",
     "title": "Conflict",
     "status": 409,
     "detail": "No available seats for this event.",
     "instance": "/events/daac104b-5573-4125-ad1b-7532ed35b452/book"
   }
   ```

4. **Check booking status after a few seconds:**
   `GET /bookings/232af52e-b74a-4500-8881-112d6d5ff1d0` returns `200 OK`:
   ```json
   {
     "id": "232af52e-b74a-4500-8881-112d6d5ff1d0",
     "eventId": "daac104b-5573-4125-ad1b-7532ed35b452",
     "status": "Confirmed",
     "createdAt": "2026-11-22T14:13:55.5768138Z",
     "processedAt": "2026-11-22T14:14:00.0482841Z"
   }
   ```

## Error Handling
All unhandled exceptions and validation errors are handled by `GlobalExceptionHandlingMiddleware` in the Presentation layer and return a standardized JSON response in the **Problem Details (RFC 7807)** format:
* `400 Bad Request` — Validation or argument errors (`ValidationException`, `ArgumentException`)
* `404 Not Found` — Requested entity was not found (`EntityNotFoundException`)
* `409 Conflict` — No available seats for the event (`NoAvailableSeatsException`) or invalid state transition (`InvalidOperationException`)
* `500 Internal Server Error` — Unexpected server error

#### Example Error Response (`404 Not Found`):
```json
{
  "status": 404,
  "detail": "Event with id 3fa85f64-5717-4562-b3fc-2c963f66afa6 was not found."
}
```

## Getting Started

### Prerequisites
* [.NET 10 SDK](https://dotnet.microsoft.com/download)
* **PostgreSQL** (a running local PostgreSQL instance or Docker container)
* **Docker** (Docker Desktop or Docker Engine) — required for running integration tests with Testcontainers
* **EF Core CLI (`dotnet-ef`)** *(optional, for creating or applying migrations manually)*:
  ```bash
  dotnet tool install --global dotnet-ef
  ```

### Database Configuration
The default PostgreSQL connection string is configured in `src/EventServiceWebApi/appsettings.json`:

```json
{
  "ConnectionStrings": {
    "DefaultConnection": "Host=localhost;Port=5432;Database=eventapi;Username=postgres;Password=postgres"
  }
}
```

If your local PostgreSQL server uses different credentials or port, update `ConnectionStrings:DefaultConnection` in `appsettings.json` or override it locally via .NET User Secrets:

```bash
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Host=localhost;Port=5432;Database=eventapi;Username=postgres;Password=<your-password>" --project src/EventServiceWebApi
```

### Database Migrations
The database schema (`events` and `bookings` tables and the cascading foreign key `FK_bookings_events_EventId`) is managed via **Entity Framework Core Migrations** located in `src/EventServiceWebApi.Infrastructure/Migrations`.

On application startup, `Program.cs` calls `app.Services.ApplyMigrations()` (an extension method in `EventServiceWebApi.Infrastructure`), which automatically creates the database if it does not exist and applies any pending migrations.

Because `AppDbContext` and migrations live in `EventServiceWebApi.Infrastructure` while `Microsoft.EntityFrameworkCore.Design` and configuration live in the startup project (`EventServiceWebApi`), pass both `--project` and `--startup-project` when running EF Core CLI commands:

* **Install EF Core CLI tool** (if not already installed):
  ```bash
  dotnet tool install --global dotnet-ef
  ```
* **Create a new migration:**
  ```bash
  dotnet ef migrations add <MigrationName> --project src/EventServiceWebApi.Infrastructure --startup-project src/EventServiceWebApi --output-dir Migrations
  ```
* **Apply migrations manually:**
  ```bash
  dotnet ef database update --project src/EventServiceWebApi.Infrastructure --startup-project src/EventServiceWebApi
  ```

### Setup & Run

1. **Clone the repository:**
   ```bash
   git clone <repository-url>
   cd EventServiceWebApi
   ```

2. **Build the solution:**
   ```bash
   dotnet build
   ```

3. **Run all tests** *(requires a running **Docker** daemon for integration tests)*:
   ```bash
   dotnet test
   ```

4. **Run the application:**
   ```bash
   dotnet run --project src/EventServiceWebApi
   ```

5. **Open [http://localhost:5115/swagger](http://localhost:5115/swagger) in your browser to explore the API.**

### Testing
The solution includes two test projects, each referencing only the specific architecture layers it tests (without referencing the Presentation project):

* **Unit tests (`tests/EventServiceWebApi.Tests/EventServiceWebApi.UnitTests.csproj`):**  
  Use the **EF Core InMemory provider** (`Microsoft.EntityFrameworkCore.InMemory`) with an isolated in-memory database per test class. They do **not** require Docker or a running PostgreSQL server and can be run separately:
  ```bash
  dotnet test tests/EventServiceWebApi.Tests
  ```

* **Integration tests (`tests/EventApi.IntegrationTests/EventServiceWebApi.IntegrationTests.csproj`):**  
  Run against a real **PostgreSQL** (`postgres:16-alpine`) container automatically managed by **Testcontainers** (`Testcontainers.PostgreSql`). **Docker must be running** before executing these tests. All integration tests share a single container via `PostgresFixture` (`IAsyncLifetime` + xUnit `ICollectionFixture`) and reset the database with `EnsureDeletedAsync()` + `MigrateAsync()` before each test. They verify EF Core migrations (tables, foreign keys, cascade delete, column length constraints) as well as all methods of `EventRepository` and `BookingRepository` (CRUD operations, all filter combinations, and pagination). They can be run separately:
  ```bash
  dotnet test tests/EventApi.IntegrationTests
  ```
