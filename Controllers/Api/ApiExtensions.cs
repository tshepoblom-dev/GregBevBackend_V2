using Gregbev.Application.DTOs;
using Gregbev.Application.Features;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

// Extensions to API controllers — assets create, clients create, cert URL
namespace Gregbev.Controllers.Api;

[Authorize]
[ApiController]
[Route("api/v1/assets")]
public class AssetsExtController : ControllerBase
{
    private IMediator M => HttpContext.RequestServices.GetRequiredService<IMediator>();

    [HttpPost, Authorize(Policy = "ManagerOrAbove")]
    public async Task<ActionResult<Guid>> Create([FromBody] CreateAssetRequest req)
    {
        var id = await M.Send(new CreateAssetCommand(req));
        return Ok(new { id });
    }
}

[Authorize]
[ApiController]
[Route("api/v1/clients")]
public class ClientsExtController : ControllerBase
{
    private IMediator M => HttpContext.RequestServices.GetRequiredService<IMediator>();

    [HttpPost, Authorize(Policy = "ManagerOrAbove")]
    public async Task<ActionResult<Guid>> Create([FromBody] CreateClientRequest req)
    {
        var id = await M.Send(new CreateClientCommand(req));
        return Ok(new { id });
    }
}

// Extend inspections controller with cert URL endpoint
[Authorize]
[ApiController]
[Route("api/v1/inspections")]
public class InspectionsCertController : ControllerBase
{
    private IMediator M => HttpContext.RequestServices.GetRequiredService<IMediator>();

    [HttpGet("{id}/certificate")]
    public async Task<ActionResult<string>> GetCertUrl(Guid id)
    {
        var url = await M.Send(new GetCertUrlQuery(id));
        return Ok(new { url });
    }
}
