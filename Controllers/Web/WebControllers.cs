using Gregbev.Application.DTOs;
using Gregbev.Application.Features;
using Gregbev.Application.Interfaces;
using Gregbev.Domain.Entities;
using Gregbev.Domain.Enums;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace Gregbev.Controllers.Web;

// ─── Account ──────────────────────────────────────────────────────────────

[AllowAnonymous]
public class AccountController : Controller
{
    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly UserManager<ApplicationUser>  _userManager;
    private readonly ITokenService                  _tokens;

    public AccountController(
        SignInManager<ApplicationUser> signInManager,
        UserManager<ApplicationUser>  userManager,
        ITokenService                  tokens)
    {
        _signInManager = signInManager;
        _userManager   = userManager;
        _tokens        = tokens;
    }

    [HttpGet]
    public IActionResult Login(string? returnUrl = null)
    {
        if (User.Identity?.IsAuthenticated == true)
            return RedirectToAction("Index", "Dashboard");

        ViewData["ReturnUrl"] = returnUrl;
        return View();
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(LoginViewModel vm, string? returnUrl = null)
    {
        if (!ModelState.IsValid) return View(vm);

        // Locate the user first so we can give a consistent error and check IsActive.
        var user = await _userManager.FindByEmailAsync(vm.Email);
        if (user is null || !user.IsActive)
        {
            ModelState.AddModelError("", "Invalid email or password.");
            return View(vm);
        }

        // SignInManager.PasswordSignInAsync handles:
        //   • password verification (via UserManager internally)
        //   • lockout tracking
        //   • issuing the Identity cookie (using our custom ClaimsPrincipalFactory)
        var result = await _signInManager.PasswordSignInAsync(
            user,
            vm.Password,
            isPersistent: true,
            lockoutOnFailure: true);

        if (result.Succeeded)
        {
            // Mint a short-lived JWT and store it in a JS-readable cookie so that
            // in-page AJAX calls to /api/v1/ can send a Bearer token.
            var (accessToken, expiresAt) = _tokens.GenerateAccessToken(user);
            Response.Cookies.Append("gb_jwt", accessToken, new CookieOptions
            {
                HttpOnly = false,
                Secure   = true,
                SameSite = SameSiteMode.Strict,
                Expires  = expiresAt,
            });

            return LocalRedirect(returnUrl ?? "/");
        }

        if (result.IsLockedOut)
        {
            ModelState.AddModelError("", "Account locked after too many failed attempts. Try again later.");
            return View(vm);
        }

        ModelState.AddModelError("", "Invalid email or password.");
        return View(vm);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        // SignInManager.SignOutAsync clears the Identity cookie (and any
        // external-auth sessions) cleanly through the Identity middleware.
        await _signInManager.SignOutAsync();
        Response.Cookies.Delete("gb_jwt");
        return RedirectToAction("Login");
    }
}

// ─── Dashboard ────────────────────────────────────────────────────────────

[Authorize]
public class DashboardController : Controller
{
    private readonly IMediator _m;
    public DashboardController(IMediator m) => _m = m;

    public async Task<IActionResult> Index()
        => View(await _m.Send(new GetDashboardQuery()));
}

// ─── Templates ────────────────────────────────────────────────────────────

[Authorize]
public class TemplatesController : Controller
{
    private readonly IMediator _m;
    public TemplatesController(IMediator m) => _m = m;

    public async Task<IActionResult> Index(TemplateCategory? category, TemplateStatus? status)
    {
        ViewBag.Categories = Enum.GetValues<TemplateCategory>();
        ViewBag.Statuses   = Enum.GetValues<TemplateStatus>();
        return View(await _m.Send(new GetTemplatesQuery(category, status)));
    }

    public IActionResult Create() => View(new CreateTemplateViewModel());

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(CreateTemplateViewModel vm)
    {
        if (!ModelState.IsValid) return View(vm);
        var id = await _m.Send(new CreateTemplateCommand(
            new CreateTemplateRequest(vm.Name, vm.Description, vm.Category,
                vm.GeneratesCertificate, null, vm.ExpiryRulesJson)));
        return RedirectToAction("Builder", new { id });
    }

    public async Task<IActionResult> Builder(Guid id)
        => View(await _m.Send(new GetTemplateDetailQuery(id)));

    [HttpPost]
    public async Task<IActionResult> SaveSections(Guid id, [FromBody] List<UpsertSectionRequest> sections)
    {
        await _m.Send(new SaveSectionsCommand(id, sections));
        return Ok();
    }

    [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = "ManagerOrAbove")]
    public async Task<IActionResult> Publish(Guid id)
    {
        await _m.Send(new PublishTemplateCommand(id));
        TempData["Success"] = "Template published.";
        return RedirectToAction("Index");
    }

    [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = "ManagerOrAbove")]
    public async Task<IActionResult> Clone(Guid id, string newName)
    {
        var newId = await _m.Send(new CloneTemplateCommand(id, newName));
        return RedirectToAction("Builder", new { id = newId });
    }
}

// ─── Inspections ─────────────────────────────────────────────────────────

[Authorize]
public class InspectionsController : Controller
{
    private readonly IMediator _m;
    public InspectionsController(IMediator m) => _m = m;

    public async Task<IActionResult> Index(InspectionStatus? status, Guid? assetId, int page = 1)
    {
        ViewBag.Statuses    = Enum.GetValues<InspectionStatus>();
        ViewBag.CurrentPage = page;
        return View(await _m.Send(new GetInspectionsQuery(assetId, status, null, page, 30)));
    }

    public async Task<IActionResult> Detail(Guid id)
    {
        var insp = await _m.Send(new GetInspectionDetailQuery(id));
        return View(insp);
    }

    public async Task<IActionResult> History(Guid id)
    {
        var insp     = await _m.Send(new GetInspectionDetailQuery(id));
        var history  = await _m.Send(new GetInspectionHistoryQuery(id));
        var certHist = await _m.Send(new GetCertHistoryQuery(id));
        return View((insp, history, certHist));
    }

    public async Task<IActionResult> Snapshot(Guid id, int revisionNumber)
    {
        var snapshot = await _m.Send(new GetRevisionSnapshotQuery(id, revisionNumber));
        ViewData["IsSnapshot"]      = true;
        ViewData["RevisionNumber"]  = revisionNumber;
        return View("Detail", snapshot);
    }

    [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = "CanApprove")]
    public async Task<IActionResult> Approve(Guid id, bool approve, string? rejectionReason)
    {
        await _m.Send(new ApproveInspectionCommand(id, new ApproveRequest(approve, rejectionReason)));
        TempData[approve ? "Success" : "Warning"] = approve ? "Inspection approved." : $"Rejected: {rejectionReason}";
        return RedirectToAction("Detail", new { id });
    }

    [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = "ManagerOrAbove")]
    public async Task<IActionResult> Reopen(Guid id, string reason, string? notes)
    {
        await _m.Send(new ReopenInspectionCommand(id, new ReopenRequest(reason, notes)));
        TempData["Success"] = "Inspection reopened for editing.";
        return RedirectToAction("Detail", new { id });
    }

    [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = "CanApprove")]
    public async Task<IActionResult> GenerateCertificate(Guid id, Guid certTemplateId)
    {
        await _m.Send(new GenerateCertCommand(id, certTemplateId));
        TempData["Success"] = "Certificate generated.";
        return RedirectToAction("Detail", new { id });
    }
}

// ─── Clients ──────────────────────────────────────────────────────────────

[Authorize]
public class ClientsController : Controller
{
    private readonly IMediator _m;
    public ClientsController(IMediator m) => _m = m;

    public async Task<IActionResult> Index([FromQuery] string? search)
        => View(await _m.Send(new GetClientsQuery(search)));

    [Authorize(Policy = "ManagerOrAbove")]
    public IActionResult Create() => View();

    [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = "ManagerOrAbove")]
    public async Task<IActionResult> Create(CreateClientRequest req)
    {
        if (!ModelState.IsValid) return View(req);

        await _m.Send(new CreateClientCommand(req));
        TempData["Success"] = "Client created.";
        return RedirectToAction("Index");
    }
}

// ─── Assets ───────────────────────────────────────────────────────────────

[Authorize]
public class AssetsController : Controller
{
    private readonly IMediator _m;
    public AssetsController(IMediator m) => _m = m;

    private const int PageSize = 25;

    public async Task<IActionResult> Index([FromQuery] Guid? clientId, int page = 1)
    {
        var result = await _m.Send(new GetAssetsPagedQuery(clientId, page, PageSize));
        ViewBag.CurrentPage = result.Page;
        ViewBag.TotalPages  = result.TotalPages;
        ViewBag.ClientId    = clientId;
        return View(result.Items);
    }

    [Authorize(Policy = "ManagerOrAbove")]
    public async Task<IActionResult> Create()
    {
        ViewBag.Sites = await BuildSiteSelectList(null);
        return View(new CreateAssetRequest(Guid.Empty, AssetType.Other, "", null, null, null, null, null, null, null));
    }

    [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = "ManagerOrAbove")]
    public async Task<IActionResult> Create(CreateAssetRequest req)
    {
        if (req.SiteId == Guid.Empty) ModelState.AddModelError(nameof(req.SiteId), "Select a site.");

        if (!ModelState.IsValid)
        {
            ViewBag.Sites = await BuildSiteSelectList(req.SiteId);
            return View(req);
        }

        await _m.Send(new CreateAssetCommand(req));
        TempData["Success"] = "Asset registered.";
        return RedirectToAction("Index");
    }

    [Authorize(Policy = "ManagerOrAbove")]
    public async Task<IActionResult> Edit(Guid id)
    {
        var asset = await _m.Send(new GetAssetForEditQuery(id));
        ViewBag.AssetId   = id;
        ViewBag.AssetName = asset.Name;
        ViewBag.SiteName  = $"{asset.ClientName} › {asset.SiteName}";
        ViewBag.ClientId   = asset.ClientId;
        ViewBag.ClientName = asset.ClientName;
        ViewBag.SiteOnlyName = asset.SiteName;
        return View(new UpdateAssetRequest(
            asset.Name, asset.AssetType, asset.Manufacturer, asset.Model,
            asset.YearOfManufacture, asset.SerialNumber, asset.AssetFgNumber,
            asset.SwlKg, asset.RopeDiaMm, asset.ReevingFalls, asset.IsActive));
    }

    [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = "ManagerOrAbove")]
    public async Task<IActionResult> Edit(Guid id, UpdateAssetRequest req)
    {
        if (!ModelState.IsValid)
        {
            var asset = await _m.Send(new GetAssetForEditQuery(id));
            ViewBag.AssetId   = id;
            ViewBag.AssetName = asset.Name;
            ViewBag.SiteName  = $"{asset.ClientName} › {asset.SiteName}";
            ViewBag.ClientId   = asset.ClientId;
            ViewBag.ClientName = asset.ClientName;
            ViewBag.SiteOnlyName = asset.SiteName;
            return View(req);
        }

        await _m.Send(new UpdateAssetCommand(id, req));
        TempData["Success"] = "Asset updated.";
        return RedirectToAction("Index");
    }

    private async Task<List<Microsoft.AspNetCore.Mvc.Rendering.SelectListItem>> BuildSiteSelectList(Guid? selectedSiteId)
    {
        var sites = await _m.Send(new GetAllSitesQuery());
        return sites.Select(s => new Microsoft.AspNetCore.Mvc.Rendering.SelectListItem(
            $"{s.ClientName} › {s.Name}", s.Id.ToString(), s.Id == selectedSiteId)).ToList();
    }
}

// ─── Users ────────────────────────────────────────────────────────────────

[Authorize(Policy = "ManagerOrAbove")]
public class UsersController : Controller
{
    private readonly IMediator _m;
    public UsersController(IMediator m) => _m = m;

    private const int PageSize = 25;

    public async Task<IActionResult> Index(int page = 1)
    {
        var result = await _m.Send(new GetUsersPagedQuery(page, PageSize));
        ViewBag.CurrentPage = result.Page;
        ViewBag.TotalPages  = result.TotalPages;
        return View(result.Items);
    }

    public IActionResult Create() => View();

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(CreateUserRequest req)
    {
        if (!ModelState.IsValid) return View(req);

        await _m.Send(new CreateUserCommand(req));
        TempData["Success"] = "User created.";
        return RedirectToAction("Index");
    }

    public async Task<IActionResult> Edit(Guid id)
    {
        var users = await _m.Send(new GetUsersQuery());
        var u = users.FirstOrDefault(x => x.Id == id)
            ?? throw new KeyNotFoundException($"User {id} not found.");
        ViewBag.UserId = id;
        var parts = u.FullName.Split(' ', 2);
        return View(new UpdateUserRequest(
            parts[0], parts.Length > 1 ? parts[1] : "",
            Enum.Parse<UserRole>(u.Role), u.LmiNumber, u.IsActive));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(Guid id, UpdateUserRequest req)
    {
        if (!ModelState.IsValid)
        {
            ViewBag.UserId = id;
            return View(req);
        }

        await _m.Send(new UpdateUserCommand(id, req));
        TempData["Success"] = "User updated.";
        return RedirectToAction("Index");
    }
}

// ─── Work Orders ──────────────────────────────────────────────────────────

[Authorize]
public class WorkOrdersController : Controller
{
    private readonly IMediator _m;
    public WorkOrdersController(IMediator m) => _m = m;

    public async Task<IActionResult> Index([FromQuery] bool? completed)
        => View(await _m.Send(new GetWorkOrdersQuery(completed)));

    [Authorize(Policy = "ManagerOrAbove")]
    public async Task<IActionResult> Create()
    {
        await PopulateCreateViewBagAsync();
        return View();
    }

    [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = "ManagerOrAbove")]
    public async Task<IActionResult> Create(CreateWorkOrderRequest req)
    {
        if (req.ClientId == Guid.Empty) ModelState.AddModelError(nameof(req.ClientId), "Select a client.");
        if (req.AssignedToId == Guid.Empty) ModelState.AddModelError(nameof(req.AssignedToId), "Select an inspector.");
        if (req.TemplateId == Guid.Empty) ModelState.AddModelError(nameof(req.TemplateId), "Select an inspection template.");

        if (!ModelState.IsValid)
        {
            await PopulateCreateViewBagAsync();
            return View(req);
        }

        await _m.Send(new CreateWorkOrderCommand(req));
        TempData["Success"] = "Work order created and inspector notified.";
        return RedirectToAction("Index");
    }

    [HttpPost, ValidateAntiForgeryToken, Authorize(Policy = "ManagerOrAbove")]
    public async Task<IActionResult> Cancel(Guid id)
    {
        await _m.Send(new CancelWorkOrderCommand(id));
        TempData["Warning"] = "Work order cancelled.";
        return RedirectToAction("Index");
    }

    private async Task PopulateCreateViewBagAsync()
    {
        var clients   = await _m.Send(new GetClientsQuery());
        var users     = await _m.Send(new GetUsersQuery());
        var templates = await _m.Send(new GetTemplatesQuery(null, TemplateStatus.Active));

        ViewBag.Clients = clients.Select(c =>
            new Microsoft.AspNetCore.Mvc.Rendering.SelectListItem(c.Name, c.Id.ToString()));
        ViewBag.Inspectors = users
            .Where(u => u.Role is "Inspector" or "Technician" or "Manager")
            .Select(u => new Microsoft.AspNetCore.Mvc.Rendering.SelectListItem(
                $"{u.FullName} ({u.Role})", u.Id.ToString()));
        ViewBag.Templates = templates.Select(t =>
            new Microsoft.AspNetCore.Mvc.Rendering.SelectListItem(
                $"{t.Name} v{t.Version}", t.Id.ToString()));
    }
}

// ─── View Models ─────────────────────────────────────────────────────────

public class LoginViewModel
{
    [System.ComponentModel.DataAnnotations.Required]
    [System.ComponentModel.DataAnnotations.EmailAddress]
    public string Email { get; set; } = "";

    [System.ComponentModel.DataAnnotations.Required]
    [System.ComponentModel.DataAnnotations.MinLength(8)]
    public string Password { get; set; } = "";
}

public class CreateTemplateViewModel
{
    [System.ComponentModel.DataAnnotations.Required]
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public TemplateCategory Category { get; set; }
    public bool GeneratesCertificate { get; set; }
    public string ExpiryRulesJson { get; set; } = """{"has6Monthly":true,"has12Monthly":true}""";
}
