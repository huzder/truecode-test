using Common;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace WebApi.Services.EnrollmentDetails;

public sealed class EnrollmentDetailsRequest : DomainRequestBase
{
    [BindRequired]
    [FromRoute(Name = "id")]
    public long EnrollmentId { get; set; }
}
