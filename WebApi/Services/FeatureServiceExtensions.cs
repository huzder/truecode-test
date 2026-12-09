using DataAccessLayer.Repositories;
using WebApi.Services.EnrollmentCancel;
using WebApi.Services.EnrollmentCreate;
using WebApi.Services.EnrollmentDetails;
using WebApi.Services.EnrollmentUpdateSeats;
using WebApi.Services.RoomLoad;
using WebApi.Services.Schedule;
using WebApi.Services.WaitlistCancel;
using WebApi.Services.WaitlistJoin;

namespace WebApi.Services;

internal static class FeatureServiceExtensions
{
    public static IServiceCollection AddFitnessFeatures(this IServiceCollection services)
    {
        services.AddScoped<BookingRepository>();
        services.AddScoped<FitnessReadRepository>();
        services.AddSingleton<RedisIdempotency>();

        services.AddScoped<IValidator<EnrollmentCreateRequest>, EnrollmentCreateValidator>();
        services.AddScoped<IValidator<EnrollmentUpdateSeatsRequest>, EnrollmentUpdateSeatsValidator>();
        services.AddScoped<IValidator<EnrollmentCancelRequest>, EnrollmentCancelValidator>();
        services.AddScoped<IValidator<EnrollmentDetailsRequest>, EnrollmentDetailsValidator>();
        services.AddScoped<IValidator<ScheduleRequest>, ScheduleValidator>();
        services.AddScoped<IValidator<RoomLoadRequest>, RoomLoadValidator>();
        services.AddScoped<IValidator<WaitlistJoinRequest>, WaitlistJoinValidator>();
        services.AddScoped<IValidator<WaitlistCancelRequest>, WaitlistCancelValidator>();

        services.AddScoped<EnrollmentCreateHandler>();
        services.AddScoped<EnrollmentUpdateSeatsHandler>();
        services.AddScoped<EnrollmentCancelHandler>();
        services.AddScoped<EnrollmentDetailsHandler>();
        services.AddScoped<ScheduleHandler>();
        services.AddScoped<RoomLoadHandler>();
        services.AddScoped<WaitlistJoinHandler>();
        services.AddScoped<WaitlistCancelHandler>();

        return services;
    }
}
