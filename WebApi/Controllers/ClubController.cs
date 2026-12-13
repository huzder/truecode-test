using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using WebApi.Infrastructure;

namespace WebApi.Controllers;

[Authorize]
[ApiController]
[ServiceFilter<ClubRequestLimit>]
[ServiceFilter<ClubExceptionFilter>]
public abstract class ClubController : BaseApiController;
