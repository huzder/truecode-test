using WebApi.Services.EnrollmentDetails;

namespace WebApi.Services.EnrollmentUpdateSeats;

public sealed record EnrollmentUpdateSeatsResponse : EnrollmentDetailsResponse
{
    internal EnrollmentUpdateSeatsResponse(EnrollmentDetailsResponse response) : base(response)
    {
    }
}
