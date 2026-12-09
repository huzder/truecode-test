using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace Common;

public abstract class DomainRequestBase : IDomainRequest
{
    [JsonIgnore]
    public long UserId { get; set; }

    [BindNever, JsonIgnore]
    public bool IsAdmin { get; internal set; }

    [BindNever, JsonIgnore]
    public DateTime RequestDateTime { get; set; }
}
