# Gregbev — Developer Handover

This is the doc to read before touching anything. README.md sells the product;
SETUP.md tells you how to run it; this doc tells you the truth about where the
project actually is, what's real vs. stubbed, and where the landmines are.

## 1. What this app is, in one paragraph

A regulatory inspection/certification platform for lifting equipment (cranes,
scaffolding, lifelines, chain blocks) for a South African company, built to
SANS 10375 / OHS Act 85 of 1993. Inspectors fill out dynamic, admin-configured
digital forms against an `Asset`; a `Manager` approves the `Inspection`; on
approval a PDF `Certificate` is generated and hashed for tamper-evidence.
Every mutation is snapshotted for full audit history. It's meant to have an
offline-first Flutter mobile app for field inspectors — **that app does not
exist yet** (see §3).

## 2. Reality check: docs vs. repo

README.md and SETUP.md describe a two-project layout:

```
backend/Gregbev/
mobile/gregbev_mobile/
```

**That structure does not exist.** The actual repo is flat — `Gregbev.csproj`
and `Gregbev.sln` sit at the repo root, alongside `Domain/`, `Application/`,
`Infrastructure/`, `Controllers/`, `Views/`, `wwwroot/`, `Migrations/`. There
is no `backend/` folder and no `mobile/` folder. Treat SETUP.md's directory
tree and `cd backend/Gregbev` instructions as aspirational, not current state.
If you reorganize into that structure later, update the docs; don't assume
they're already accurate.

## 3. What's actually built vs. stubbed vs. missing

| Area | Status |
|---|---|
| Web portal (MVC) + REST API (single ASP.NET Core 8 project) | **Built** |
| EF Core schema, migrations, multi-tenant + soft-delete | **Built** |
| CQRS handlers (35+, MediatR) for templates/inspections/sync/etc. | **Built** |
| PDF certificate generation (QuestPDF, EOT crane cert + generic) | **Built** |
| Inspection/certificate versioning & audit trail | **Built** |
| JWT + cookie dual auth, RBAC policies | **Built** |
| Flutter mobile app | **Does not exist.** No `mobile/` folder in the repo at all. |
| Push/email notifications | **Stub.** `NotificationService` in [Infrastructure/Services/Services.cs](Infrastructure/Services/Services.cs) just logs — no Firebase/SendGrid wired in. The `ExpiryAlertJob` Hangfire job calls this, so expiry warnings currently reach nobody. |
| Automated tests | **None.** Single `.csproj` in the solution — no test project exists. |
| CI/CD | **None.** No `.github/workflows`, no pipeline config. |
| Observability | **None.** No structured logging (Serilog/App Insights/OpenTelemetry), no health-check endpoints. |
| Rate limiting | **None** on the API (mobile sync/media endpoints included). |
| Hangfire dashboard auth | **Unsecured.** `/jobs` is mapped with no filter — anyone who reaches the route can see/manage background jobs. |

## 4. Known bug: connection string key mismatch

- `AppDbContext` (Program.cs:29) reads `ConnectionStrings:DefaultConnection`.
- Hangfire (Program.cs:121) reads `ConnectionStrings:Default`.
- `appsettings.json` only defines `DefaultConnection`.
- `appsettings.Development.json` only defines `Default`.

Net effect: in Development, EF Core silently falls back to the **base**
`appsettings.json` connection string (the SQLEXPRESS one), not the localdb
one SETUP.md tells you to expect — because config layers merge and
`DefaultConnection` isn't overridden. In Production, `Default` is never set
at all, so `UseSqlServerStorage` gets a null connection string and Hangfire
will fail at startup. Fix by picking one key name and using it consistently
in both files and both call sites.

## 5. Architecture cheat sheet

- **Single project, dual auth.** `/api/v1/*` (attribute-routed controllers,
  `Controllers/Api/ApiControllers.cs`) → JWT Bearer. `/` MVC routes
  (`Controllers/Web/`) → cookies. Both schemes registered in `Program.cs`.
  The web portal stores its JWT in a `gb_jwt` cookie and calls the API via
  fetch from Razor pages.
- **CQRS via MediatR.** All business logic lives in
  [Application/Features/Handlers.cs](Application/Features/Handlers.cs) (857
  lines, 35+ handlers) plus `MissingHandlers.cs`. Controllers are thin —
  they just `M.Send(...)`. FluentValidation + logging run as MediatR pipeline
  behaviours (`Application/Common/Behaviours/`).
- **Domain model** — [Domain/Entities/Entities.cs](Domain/Entities/Entities.cs),
  [Domain/Enums/Enums.cs](Domain/Enums/Enums.cs). Core chain:
  `Organisation → Client → Site → Asset → Inspection → InspectionResponse`,
  with `FormTemplate → FormSection → FormField` as the dynamic form engine,
  and `Inspection → InspectionRevision → ResponseRevision` as the audit trail.
  `Certificate → CertificateRevision` mirrors that for PDFs.
- **Multi-tenancy & soft delete** — entities inherit `OrgScopedEntity` /
  `BaseEntity` (check `Domain/Common/`); global query filters enforce both.
  Don't bypass `AppDbContext` with raw SQL or you'll leak across orgs.
- **Sync model** — every syncable entity carries a `SyncId` (Guid) set by the
  client device for dedup. `SyncQueueEntry` records pending mobile writes.
  Conflict resolution is last-writer-wins by `LastModifiedAt`, except
  approved/certificate-issued inspections are locked from mobile edits
  (see `Inspection.IsEditableBy`).
- **Background jobs (Hangfire)** — registered in `Infrastructure/BackgroundJobs/`,
  scheduled in `JobRegistry.Register` (Program.cs:212): `ExpiryAlertJob`,
  `SyncRetryJob`, `WeeklyReportJob`.

## 6. API surface (source of truth for the mobile app)

Full DTOs: [Application/DTOs/Dtos.cs](Application/DTOs/Dtos.cs).
Full routes: [Controllers/Api/ApiControllers.cs](Controllers/Api/ApiControllers.cs).
Swagger at `/swagger` in Development. Controllers: `AuthController`,
`TemplatesController`, `InspectionsController`, `SyncController`,
`AssetsController`, `ClientsController`, `UsersController`,
`WorkOrdersController`, `DashboardApiController`. Auth policies:
`CanApprove` / `ManagerOrAbove` (Manager+SuperAdmin), `InspectorOrAbove`.

## 7. Where to start

1. Fix the connection-string mismatch (§4) — it'll bite you or whoever
   deploys this next.
2. Decide whether the Flutter app gets built here (see
   `FLUTTER_APP_PROMPT.md` for a ready-to-run Claude Code prompt) or is a
   separate repo — SETUP.md currently assumes the latter (`mobile/` as a
   sibling folder).
3. Wire real notifications (`NotificationService`) before relying on expiry
   alerts for anything — they currently no-op.
4. Add a test project before touching `Handlers.cs` — there's no safety net
   on the approval/certificate-generation path right now.
5. Secure `/jobs` (Hangfire dashboard) before any non-local deployment.

Default seeded login: `admin@gregbev.co.za` / `Admin@123!` (SuperAdmin).
Change this before any real deployment — it's created unconditionally by
`DbSeeder.SeedAsync` on every Development/Staging boot.