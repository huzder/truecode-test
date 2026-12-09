using Common.Database.Repositories.Generic;
using DataAccessLayer.Entities;
using Microsoft.EntityFrameworkCore;

namespace DataAccessLayer.Repositories;

internal sealed class RoomRepository : GenericRepository<Room>, IRoomRepository
{
    public RoomRepository(DbSet<Room> dbSet)
        : base(dbSet)
    {
    }
}
