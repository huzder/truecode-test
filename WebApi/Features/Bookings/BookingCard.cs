using DataAccessLayer;
using Microsoft.EntityFrameworkCore;
using WebApi.Infrastructure;

namespace WebApi.Features.Bookings;

internal sealed record RoomInfo(long Id, string Name);
internal sealed record TrainingInfo(long Id, string Title, DateTime StartsAt, int DurationMinutes,
    bool IsCancelled, RoomInfo Room);
internal sealed record PassInfo(int RemainingVisits, DateOnly ValidUntil);
internal sealed record BookingCard(long Id, string Status, int Seats, DateTime CreatedAt, TrainingInfo Class, PassInfo Pass)
{
    public static async Task<BookingCard> Read(ClubDbContext db, long userId, long id, CancellationToken ct)
    {
        var cards = from e in db.Enrollments.IgnoreQueryFilters()
                    join p in db.Passes on e.UserId equals p.UserId
                    where e.Id == id && e.UserId == userId && (e.Status == "active" || e.Status == "cancelled")
                    select new BookingCard(e.Id, e.Status, e.Seats, e.CreatedAt,
                        new TrainingInfo(e.Class.Id, e.Class.Title, e.Class.StartsAt, e.Class.DurationMinutes,
                            e.Class.IsCancelled, new RoomInfo(e.Class.RoomId, e.Class.Room.Name)),
                        new PassInfo(p.RemainingVisits, p.ValidUntil));
        return await cards.SingleOrDefaultAsync(ct) ?? throw ClubRejection.Missing();
    }
}
