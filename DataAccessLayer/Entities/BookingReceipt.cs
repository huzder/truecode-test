using System.ComponentModel.DataAnnotations;

namespace DataAccessLayer.Entities;

public sealed class BookingReceipt
{
    [Key]
    public required string Digest { get; init; }
    public long ClassId { get; init; }
    public int Seats { get; init; }
    public required string Response { get; init; }
}
