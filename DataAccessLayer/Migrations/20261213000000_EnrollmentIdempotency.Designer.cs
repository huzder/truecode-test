using DataAccessLayer;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DataAccessLayer.Migrations;

[DbContext(typeof(ClubDbContext))]
[Migration("20261213000000_EnrollmentIdempotency")]
partial class EnrollmentIdempotency
{
}
