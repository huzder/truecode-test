using System.ComponentModel.DataAnnotations;
using Common;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace WebApi.Services.Schedule;

public sealed class ScheduleRequest : DomainRequestBase
{
    [BindRequired]
    [FromQuery(Name = "from")]
    public DateTime From { get; set; }

    [BindRequired]
    [FromQuery(Name = "to")]
    public DateTime To { get; set; }

    [FromQuery(Name = "roomId")]
    public long? RoomId { get; set; }

    [Range(1, 100)]
    [FromQuery(Name = "limit")]
    public int Limit { get; set; } = 20;

    [StringLength(ScheduleCursor.MaxTokenLength)]
    [DisplayFormat(ConvertEmptyStringToNull = false)]
    [FromQuery(Name = "continuationToken")]
    public string? ContinuationToken { get; set; }
}
