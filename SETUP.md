# Gregbev Inspection Platform — Setup Guide

## What's in this repository

```
Gregbev.sln
├── backend/Gregbev/            Single ASP.NET Core 8 project
│   ├── Domain/                   Entities, enums, value objects
│   ├── Application/              MediatR handlers, DTOs, validators
│   │   ├── Features/Handlers.cs  All 35+ use-case handlers
│   │   └── Features/MissingHandlers.cs  Snapshot, sync pull, etc.
│   ├── Infrastructure/           EF Core, blob, PDF, Hangfire jobs
│   ├── Controllers/Api/          JWT-authenticated REST API (/api/v1/)
│   ├── Controllers/Web/          Cookie-authenticated MVC portal
│   ├── Views/                    Razor views for every route
│   └── wwwroot/                  site.css, site.js, builder.js
└── mobile/gregbev_mobile/      Flutter offline-first mobile app
    ├── android/                  Native Android config + permissions
    ├── ios/Runner/Info.plist     iOS permission strings
    └── lib/
        ├── core/                 API client, auth, DB, router, sync
        └── features/             Login, dashboard, inspections, assets
```

---

## Prerequisites

| Tool | Min version |
|------|------------|
| .NET SDK | 8.0 |
| SQL Server or LocalDB | 2019 |
| Flutter SDK | 3.16 |
| Azurite (Azure blob emulator) | Latest |
| Android Studio / Xcode | Latest |

---

## Backend quick start

```bash
# 1. Enter the project folder
cd backend/Gregbev

# 2. Set local secrets (never commit real values)
dotnet user-secrets set "Jwt:Secret" "your-32-char-dev-secret-here"

# 3. Start Azurite in a separate terminal for blob storage
npx azurite --silent

# 4. Run — auto-migrates and seeds on first boot
dotnet run

# App starts at:  https://localhost:5000
# Swagger UI:     https://localhost:5000/swagger
# Hangfire:       https://localhost:5000/jobs
# MVC Portal:     https://localhost:5000  (login page)
```

### Default credentials (seeded automatically)
| Field | Value |
|-------|-------|
| Email | `admin@gregbev.co.za` |
| Password | `Admin@123!` |
| Role | SuperAdmin |

### Add EF migrations after schema changes
```bash
cd backend/Gregbev
dotnet ef migrations add YourMigrationName
dotnet ef database update
```

No `--project` / `--startup-project` flags needed — single project.

---

## Mobile quick start

```bash
cd mobile/gregbev_mobile

# Install packages
flutter pub get

# Generate Drift DB code + Retrofit clients
dart run build_runner build --delete-conflicting-outputs

# Run on Android emulator (10.0.2.2 maps to host localhost)
flutter run --dart-define=API_BASE_URL=https://10.0.2.2:5000/api/v1

# Run on iOS simulator
flutter run --dart-define=API_BASE_URL=https://localhost:5000/api/v1
```

### Production build
```bash
# Android APK
flutter build apk \
  --dart-define=API_BASE_URL=https://api.gregbev.co.za/api/v1

# iOS IPA
flutter build ipa \
  --dart-define=API_BASE_URL=https://api.gregbev.co.za/api/v1
```

---

## End-to-end test walkthrough

1. **Web portal** → Templates → *EOT Crane Service Checklist* → confirm Active
2. **Web portal** → Clients → New client → enter *Kolomela*
3. **Web portal** → Assets → New asset → assign to a site under Kolomela
4. **Web portal** → Users → Invite user → role: Inspector
5. **Mobile** → Login as the inspector
6. **Mobile** → Scan the asset QR code (or go Assets → select asset → New inspection)
7. Fill in all checklist sections; tap **Submit for review**
8. **Web portal** → Inspections → find it in *Pending Review* → **Approve**
9. **Generate certificate** → download the PDF

---

## Architecture notes

### Single project, dual auth
One ASP.NET Core app handles both:
- **`/api/v1/`** routes → JWT Bearer auth (for Flutter)
- **`/` (MVC)** routes → Cookie auth (for the web portal)

Both schemes are registered in `Program.cs`. The web portal stores a JWT in a
`gb_jwt` cookie after login so the Razor pages can call `/api/v1/` via fetch.

### Offline-first sync
The Flutter app writes everything to local SQLite (Drift) first. A background
isolate monitors connectivity and drains a `SyncQueue` table to the server.
Each entity uses a device-generated UUID (`SyncId`) for deduplication so safe
retries are possible. Conflict resolution is last-writer-wins for draft
inspections; approved inspections cannot be overwritten from mobile.

### Version control
Every inspection mutation creates an `InspectionRevision` with:
- Full JSON snapshot of all responses at that moment
- Per-field `ResponseRevision` diff records (before/after)
- Trigger type, reason, editor identity, timestamp
- Device-origin flag (sync push vs web)

Certificates are versioned via `CertificateRevision`. Superseded PDFs are
never deleted from blob storage.

---

## Production deployment checklist

- [ ] Replace `Jwt:Secret` with a cryptographically random 256-bit value
- [ ] Set `ConnectionStrings:Default` to production SQL Server
- [ ] Set `Azure:StorageConnectionString` to real storage account
- [ ] Set `Azure:BlobContainer` to production container name
- [ ] Update `AllowedOrigins` to your production domain(s)
- [ ] Configure reverse proxy (IIS / nginx / Azure App Service) with HTTPS
- [ ] Set up SQL Server scheduled backups
- [ ] Implement Firebase Cloud Messaging in `NotificationService`
- [ ] Implement SendGrid / SMTP in `NotificationService.EmailAsync`
- [ ] Change default admin password immediately after first login
- [ ] Restrict Hangfire dashboard: add IP filter or require MFA

