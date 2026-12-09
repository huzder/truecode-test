using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using Common;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace WebApi.Services;

public abstract class IdempotentEnrollmentRequest : DomainRequestBase, IValidatableObject
{
    [FromHeader(Name = "Idempotency-Key"), Required, JsonIgnore]
    public string IdempotencyKey { get; set; } = string.Empty;

    [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow), Required]
    public EnrollmentSeatsBody Body { get; init; } = null!;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        var errors = new List<ValidationResult>();
        Validator.TryValidateObject(Body, new ValidationContext(Body), errors, validateAllProperties: true);
        return errors;
    }
}

public sealed class EnrollmentSeatsBody
{
    [JsonRequired]
    [JsonNumberHandling(JsonNumberHandling.Strict)]
    public long ClassId { get; init; }

    [JsonRequired]
    [JsonNumberHandling(JsonNumberHandling.Strict)]
    [Range(1, int.MaxValue)]
    public int Seats { get; init; }
}
