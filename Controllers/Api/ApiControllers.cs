using Gregbev.Application.DTOs;
using Gregbev.Application.Features;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Gregbev.Controllers.Api;

[ApiController]
[Route("api/v1/[controller]")]
public abstract class ApiBase : ControllerBase
{
    protected IMediator M => HttpContext.RequestServices.GetRequiredService<IMediator>();
}

// ─── Auth ─────────────────────────────────────────────────────────────────

[AllowAnonymous]
public class AuthController : ApiBase
{
    [HttpPost("login")]
    public async Task<ActionResult<LoginResponse>> Login([FromBody] LoginRequest req)
        => Ok(await M.Send(new LoginCommand(req.Email, req.Password)));

    [HttpPost("refresh")]
    public async Task<ActionResult<LoginResponse>> Refresh([FromBody] RefreshRequest req)
        => Ok(await M.Send(new RefreshTokenCommand(req.RefreshToken)));

    [HttpPost("revoke"), Authorize]
    public async Task<IActionResult> Revoke([FromBody] RefreshRequest req)
    {
        await M.Send(new RevokeTokenCommand(req.RefreshToken));
        return NoContent();
    }
}

// ─── Templates ────────────────────────────────────────────────────────────

[Authorize, Route("api/v1/Templates")]
public class TemplatesApiController : ApiBase
{
    [HttpGet]
    public async Task<ActionResult<List<TemplateListDto>>> GetAll(
        [FromQuery] Domain.Enums.TemplateCategory? category,
        [FromQuery] Domain.Enums.TemplateStatus?   status)
        => Ok(await M.Send(new GetTemplatesQuery(category, status)));

    [HttpGet("{id}")]
    public async Task<ActionResult<TemplateDetailDto>> GetById(Guid id)
        => Ok(await M.Send(new GetTemplateDetailQuery(id)));

    [HttpGet("{id}/mobile-bundle")]
    public async Task<ActionResult<TemplateDetailDto>> MobileBundle(Guid id)
        => Ok(await M.Send(new GetTemplateDetailQuery(id)));

    [HttpPost, Authorize(Policy = "ManagerOrAbove")]
    public async Task<ActionResult<Guid>> Create([FromBody] CreateTemplateRequest req)
    {
        var id = await M.Send(new CreateTemplateCommand(req));
        return CreatedAtAction(nameof(GetById), new { id }, id);
    }

    [HttpPut("{id}/sections"), Authorize(Policy = "ManagerOrAbove")]
    public async Task<IActionResult> SaveSections(Guid id, [FromBody] List<UpsertSectionRequest> sections)
    {
        await M.Send(new SaveSectionsCommand(id, sections));
        return NoContent();
    }

    [HttpPut("{id}/publish"), Authorize(Policy = "ManagerOrAbove")]
    public async Task<ActionResult<TemplateDetailDto>> Publish(Guid id)
        => Ok(await M.Send(new PublishTemplateCommand(id)));

    [HttpPost("{id}/clone"), Authorize(Policy = "ManagerOrAbove")]
    public async Task<ActionResult<Guid>> Clone(Guid id, [FromBody] string newName)
    {
        var newId = await M.Send(new CloneTemplateCommand(id, newName));
        return CreatedAtAction(nameof(GetById), new { id = newId }, newId);
    }
}

// ─── Inspections ──────────────────────────────────────────────────────────

[Authorize, Route("api/v1/Inspections")]
public class InspectionsApiController : ApiBase
{
    [HttpGet]
    public async Task<ActionResult<List<InspectionListDto>>> GetAll(
        [FromQuery] Guid? assetId, [FromQuery] Domain.Enums.InspectionStatus? status,
        [FromQuery] Guid? inspectorId, [FromQuery] int page = 1, [FromQuery] int pageSize = 30)
        => Ok(await M.Send(new GetInspectionsQuery(assetId, status, inspectorId, page, pageSize)));

    [HttpGet("{id}")]
    public async Task<ActionResult<InspectionDetailDto>> GetById(Guid id)
        => Ok(await M.Send(new GetInspectionDetailQuery(id)));

    [HttpPost]
    public async Task<ActionResult<Guid>> Create([FromBody] CreateInspectionRequest req)
    {
        var id = await M.Send(new CreateInspectionCommand(req));
        return CreatedAtAction(nameof(GetById), new { id }, id);
    }

    [HttpPut("{id}/submit")]
    public async Task<IActionResult> Submit(Guid id, [FromBody] SubmitInspectionRequest req)
    {
        await M.Send(new SubmitInspectionCommand(id, req));
        return NoContent();
    }

    [HttpPut("{id}/approve"), Authorize(Policy = "CanApprove")]
    public async Task<IActionResult> Approve(Guid id, [FromBody] ApproveRequest req)
    {
        await M.Send(new ApproveInspectionCommand(id, req));
        return NoContent();
    }

    [HttpPatch("{id}")]
    public async Task<IActionResult> Edit(Guid id, [FromBody] EditInspectionRequest req)
    {
        await M.Send(new EditInspectionCommand(id, req));
        return NoContent();
    }

    [HttpPut("{id}/reopen"), Authorize(Policy = "ManagerOrAbove")]
    public async Task<IActionResult> Reopen(Guid id, [FromBody] ReopenRequest req)
    {
        await M.Send(new ReopenInspectionCommand(id, req));
        return NoContent();
    }

    [HttpPost("{id}/certificate"), Authorize(Policy = "CanApprove")]
    public async Task<IActionResult> GenerateCert(Guid id, [FromQuery] Guid certTemplateId)
    {
        await M.Send(new GenerateCertCommand(id, certTemplateId));
        return NoContent();
    }

    [HttpGet("{id}/history")]
    public async Task<ActionResult<List<RevisionDto>>> History(Guid id)
        => Ok(await M.Send(new GetInspectionHistoryQuery(id)));

    [HttpGet("{id}/history/{revisionNumber}")]
    public async Task<ActionResult<InspectionDetailDto>> Snapshot(Guid id, int revisionNumber)
        => Ok(await M.Send(new GetRevisionSnapshotQuery(id, revisionNumber)));

    [HttpGet("{id}/certificates/history")]
    public async Task<ActionResult<List<CertRevisionDto>>> CertHistory(Guid id)
        => Ok(await M.Send(new GetCertHistoryQuery(id)));
}

// ─── Sync ─────────────────────────────────────────────────────────────────

[Authorize, Route("api/v1/sync")]
public class SyncController : ApiBase
{
    [HttpPost("push")]
    public async Task<ActionResult<SyncPushResult>> Push([FromBody] SyncPushRequest req)
        => Ok(await M.Send(new SyncPushCommand(req)));

    [HttpGet("pull")]
    public async Task<ActionResult<SyncPullResponse>> Pull([FromQuery] DateTimeOffset since)
        => Ok(await M.Send(new SyncPullQuery(since)));

    [HttpPost("media"), RequestSizeLimit(50_000_000)]
    public async Task<ActionResult<string>> UploadMedia(
        [FromQuery] Guid inspectionId, IFormFile file)
    {
        await using var stream = file.OpenReadStream();
        var key = await HttpContext.RequestServices
            .GetRequiredService<Application.Interfaces.IBlobStorage>()
            .UploadAsync(stream, file.FileName, file.ContentType);
        return Ok(new { blobKey = key });
    }
}

// ─── Assets ───────────────────────────────────────────────────────────────

[Authorize, Route("api/v1/Assets")]
public class AssetsApiController : ApiBase
{
    [HttpGet]
    public async Task<ActionResult<List<AssetDto>>> GetAll([FromQuery] Guid? clientId)
        => Ok(await M.Send(new GetAssetsQuery(clientId)));

    [HttpGet("qr/{qrCode}")]
    public async Task<ActionResult<AssetDto>> ByQr(string qrCode)
        => Ok(await M.Send(new GetAssetByQrQuery(qrCode)));
}

// ─── Clients ──────────────────────────────────────────────────────────────

[Authorize, Route("api/v1/Clients")]
public class ClientsApiController : ApiBase
{
    [HttpGet]
    public async Task<ActionResult<List<ClientListDto>>> GetAll([FromQuery] string? search)
        => Ok(await M.Send(new GetClientsQuery(search)));

    [HttpGet("{id}/sites")]
    public async Task<ActionResult<List<SiteListDto>>> GetSites(Guid id)
        => Ok(await M.Send(new GetSitesByClientQuery(id)));
}

// ─── Users ────────────────────────────────────────────────────────────────

[Authorize, Route("api/v1/Users")]
public class UsersApiController : ApiBase
{
    [HttpGet, Authorize(Policy = "ManagerOrAbove")]
    public async Task<ActionResult<List<UserListDto>>> GetAll()
        => Ok(await M.Send(new GetUsersQuery()));

    [HttpPost, Authorize(Policy = "ManagerOrAbove")]
    public async Task<ActionResult<Guid>> Create([FromBody] CreateUserRequest req)
        => Ok(new { id = await M.Send(new CreateUserCommand(req)) });

    [HttpPut("{id}"), Authorize(Policy = "ManagerOrAbove")]
    public async Task<IActionResult> Update(Guid id, [FromBody] UpdateUserRequest req)
    {
        await M.Send(new UpdateUserCommand(id, req));
        return NoContent();
    }
}

// ─── Work Orders ──────────────────────────────────────────────────────────

[Authorize, Route("api/v1/work-orders")]
public class WorkOrdersApiController : ApiBase
{
    [HttpGet]
    public async Task<ActionResult<List<WorkOrderListDto>>> GetAll([FromQuery] bool? completed)
        => Ok(await M.Send(new GetWorkOrdersQuery(completed)));

    [HttpPost, Authorize(Policy = "ManagerOrAbove")]
    public async Task<ActionResult<Guid>> Create([FromBody] CreateWorkOrderRequest req)
        => Ok(new { id = await M.Send(new CreateWorkOrderCommand(req)) });
}

// ─── Dashboard ────────────────────────────────────────────────────────────

[Authorize, Route("api/v1/dashboard")]
public class DashboardApiController : ApiBase
{
    [HttpGet("summary")]
    public async Task<ActionResult<DashboardDto>> Summary()
        => Ok(await M.Send(new GetDashboardQuery()));
}
