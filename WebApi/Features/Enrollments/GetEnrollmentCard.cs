using DataAccessLayer.UnitOfWork;
using MediatR;

namespace WebApi.Features.Enrollments;

public sealed record GetEnrollmentCardQuery(long UserId, long EnrollmentId) : IRequest<EnrollmentCardDetailsResponse>;

public sealed record EnrollmentCardDetailsResponse(
    long Id,
    string Status,
    int Seats,
    DateTime CreatedAt,
    EnrollmentCardClassResponse Class,
    EnrollmentCardPassResponse Pass);

public sealed record EnrollmentCardClassResponse(
    long Id,
    string Title,
    DateTime StartsAt,
    int DurationMinutes,
    bool IsCancelled,
    EnrollmentCardRoomResponse Room);

public sealed record EnrollmentCardRoomResponse(long Id, string Name);

public sealed record EnrollmentCardPassResponse(int RemainingVisits, DateOnly ValidUntil);

public sealed class GetEnrollmentCardHandler(IUnitOfWork unitOfWork)
    : IRequestHandler<GetEnrollmentCardQuery, EnrollmentCardDetailsResponse>
{
    public async Task<EnrollmentCardDetailsResponse> Handle(GetEnrollmentCardQuery request, CancellationToken ct)
    {
        var enrollment = await unitOfWork.Enrollment.GetCardAsync(request.EnrollmentId, request.UserId, ct)
            ?? throw new ApiProblemException(404, "Enrollment not found");
        var pass = await unitOfWork.Pass.GetByUserAsync(request.UserId, ct)
            ?? throw new ApiProblemException(404, "Enrollment not found");

        return new(
            enrollment.Id,
            enrollment.Status,
            enrollment.Seats,
            enrollment.CreatedAt,
            new(
                enrollment.Class.Id,
                enrollment.Class.Title,
                enrollment.Class.StartsAt,
                enrollment.Class.DurationMinutes,
                enrollment.Class.IsCancelled,
                new(enrollment.Class.Room.Id, enrollment.Class.Room.Name)),
            new(pass.RemainingVisits, pass.ValidUntil));
    }
}
