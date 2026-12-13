using System.ComponentModel.DataAnnotations;

namespace WebApi.Features.Enrollments;

public sealed class CreateEnrollmentRequest
{
    [Required]
    public long? ClassId { get; init; }

    [Required]
    public int? Seats { get; init; }
}
