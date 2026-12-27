using EventServiceWebApi.Application.BackgroundServices;
using EventServiceWebApi.Application.Interfaces;
using EventServiceWebApi.Application.Services;
using Microsoft.Extensions.DependencyInjection;

namespace EventServiceWebApi.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddScoped<IEventService, EventService>();
        services.AddScoped<IBookingService, BookingService>();

        services.AddHostedService<BookingProcessingService>();

        return services;
    }
}
