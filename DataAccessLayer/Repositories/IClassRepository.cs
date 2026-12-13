using Common.Database.Repositories.Generic;
using DataAccessLayer.Entities;

namespace DataAccessLayer.Repositories;

public interface IClassRepository : IGenericRepository<Class>
{
    Task<Class?> GetWithEnrollmentsAsync(long id, CancellationToken ct = default);
    Task<List<Class>> GetSchedulePageAsync(DateTime from, DateTime to, long? roomId, DateTime? afterStartsAt, long? afterId, int take, CancellationToken ct = default);
    Task<List<Class>> GetLoadClassesAsync(DateTime from, DateTime toExclusive, long? roomId, CancellationToken ct = default);
}
