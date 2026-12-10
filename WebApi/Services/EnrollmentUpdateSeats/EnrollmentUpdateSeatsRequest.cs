using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using Common;

namespace WebApi.Services.EnrollmentUpdateSeats;

public sealed class EnrollmentUpdateSeatsRequest : DomainRequestBase
{
    [JsonIgnore]
    public long Id { get; set; }

    [JsonRequired]
    [JsonNumberHandling(JsonNumberHandling.Strict)]
    [Range(1, int.MaxValue)]
    public int Seats { get; init; }
}
