using Common.Database.Repositories.Generic;
using DataAccessLayer.Entities;
using Microsoft.EntityFrameworkCore;

namespace DataAccessLayer.Repositories;

public class ClassRepository : GenericRepository<Class>, IClassRepository
{
    public ClassRepository(DbSet<Class> dbSet)
        : base(dbSet)
    {
    }

    public async Task<Class?> GetWithEnrollmentsAsync(long id, CancellationToken ct = default)
    {
        return await _dbSet
            .IgnoreQueryFilters()
            .Include(x => x.Enrollments)
            .Include(x => x.Room)
            .FirstOrDefaultAsync(x => x.Id == id, ct);
    }

    public async Task<List<Class>> GetSchedulePageAsync(
        DateTime from, DateTime to, long? roomId, DateTime? afterStartsAt, long? afterId, int take, CancellationToken ct = default)
    {
        var query = _dbSet.AsNoTracking()
            .Where(x => x.StartsAt >= from && x.StartsAt < to)
            .Where(x => roomId == null || x.RoomId == roomId)
            .Where(x => afterStartsAt == null || x.StartsAt > afterStartsAt || (x.StartsAt == afterStartsAt && x.Id > afterId))
            .OrderBy(x => x.StartsAt).ThenBy(x => x.Id)
            .Take(take)
            .Include(x => x.Room)
            .Include(x => x.Enrollments.Where(e => e.Status == "active"));
        return await query.ToListAsync(ct);
    }

    public async Task<List<Class>> GetLoadClassesAsync(DateTime from, DateTime toExclusive, long? roomId, CancellationToken ct = default)
    {
        return await _dbSet.AsNoTracking()
            .Where(x => x.StartsAt >= from && x.StartsAt < toExclusive && !x.IsCancelled)
            .Where(x => roomId == null || x.RoomId == roomId)
            .OrderBy(x => x.StartsAt).ThenBy(x => x.RoomId)
            .Include(x => x.Room)
            .Include(x => x.Enrollments.Where(enrollment => enrollment.Status == "active"))
            .ToListAsync(ct);
    }
}
