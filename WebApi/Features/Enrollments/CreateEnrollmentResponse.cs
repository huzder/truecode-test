namespace WebApi.Features.Enrollments;

public sealed record CreateEnrollmentResponse(long Id, long ClassId, int Seats, string Status, DateTime CreatedAt);
