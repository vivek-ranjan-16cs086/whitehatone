# WhitehatOne Project Context

## Purpose

WhitehatOne is an ASP.NET Core 10 HR and attendance platform with a web admin portal, a standalone API, a React Native mobile client, and optional face-verification services. It supports employee records, offices, shifts, attendance, leave, payroll, performance, organization setup, access management, activity tracking, and manual attendance.

## Repository layout

- `Whitehatone.Web/` — ASP.NET Core MVC website and admin portal. Views are Razor `.cshtml` files; static assets are under `wwwroot/`.
- `Whitehatone.Api/` — standalone REST API v1, authentication, OpenAPI/Swagger, and API configuration.
- `Whitehatone.Endpoints/` — shared attendance/access endpoint and data-layer code used by the hosts.
- `mobile/` — React Native/Expo application for employee check-in and check-out.
- `face-service/` — optional Python DeepFace embedding service.
- `AttendanceChecks/` — executable checks and tests for attendance, authorization, face matching, and liveness.
- `WhitehatOne.complete.sql` — database schema/data reference. Back up the database before deployment or schema changes.
- `FACE-ATTENDANCE-AUDIT.md` — face-attendance security and validation notes.

## Local development

Use the .NET 10 SDK. From the solution root, run in separate terminals:

```powershell
dotnet watch --project Whitehatone.Api
dotnet watch --project Whitehatone.Web
```

The web app runs at `http://localhost:5120`; the API runs at `http://localhost:5269/api/v1`. Configure the same MySQL connection, JWT signing key, and shared ASP.NET Data Protection key directory for both hosts. Use environment variables or a secret manager; never commit credentials, invitation codes, JWT keys, face-service tokens, or biometric data.

The mobile app requires Node/npm:

```powershell
cd mobile
npm ci
npm start
```

Set `EXPO_PUBLIC_API_ORIGIN` to the HTTPS API origin before using a physical device.

## Attendance and face verification

Employees must have an office and shift. The web and mobile flows send attendance actions with current GPS. Enrolled employees require face matching for check-in and check-out. Location and face matching reduce risk but do not prove physical presence or prevent every replay attack; validate against the target devices and retain a manual HR fallback.

Local Windows x64 face verification is the default and uses OpenCV/SFace plus MiniFASNet-V2 liveness components. The optional DeepFace service runs from `face-service` on port `8100`. AWS Rekognition is another supported provider. Keep face images and request bodies out of logs, obtain consent before enrollment, protect encrypted enrollment data and Data Protection keys, and provide a human review path for failed matches.

Important configuration includes `Face__Enabled`, `Face__Provider`, `Face__LivenessValidated`, `Face__LivenessThreshold`, `Face__ServiceUrl`, `Face__ServiceToken`, `GoogleMaps__BrowserKey`, `ConnectionStrings__Default`, `Jwt__Key`, and `Registration__Invite`. Production must use HTTPS and durable, restricted Data Protection keys.

## Admin UI standards

- List modules only in the sidebar, grouped and limited to the signed-in user’s permissions. Do not repeat them as tiles or shortcuts on the dashboard.
- Keep modules compact and focused. Each CRUD module has separate `Add.cshtml`, `Edit.cshtml`, and `List.cshtml` views and separate routes/actions.
- `List` is the main page: title, compact toolbar, Add New link, readable table, search, and pagination where useful.
- `Add` and `Edit` contain only the focused form plus Save and Cancel/Back to List actions.
- Put Edit and Delete actions on list rows. Show active/inactive status clearly and provide concise status actions where supported.
- All delete and active/inactive mutations require the shared `HrUI.confirm` dialog in `Whitehatone.Web/wwwroot/js/management-ui.js`. Do not use native `confirm()` or a separate delete page.
- Preserve server authorization, antiforgery protection, validation, and record/history safeguards. A cancelled confirmation must not mutate data.
- Do not underline links, including hover and focus states. Keep visible keyboard focus outlines.
- WhitehatRealty screenshots are workflow/simplicity references only; retain WhitehatOne branding.

## API essentials

- `POST /api/v1/auth/register` — registration with email, password, and invitation code.
- `POST /api/v1/auth/login` — returns a bearer token.
- `GET /api/v1/me` — authenticated profile.
- `GET /api/v1/attendance/me` — assigned office, shift, and today’s punches.
- `POST /api/v1/attendance/me/punch-frames` and `/punches` — camera verification and punch submission.
- `GET /api/v1/attendance/me/history?from=YYYY-MM-DD&to=YYYY-MM-DD` — employee history.

Passwords require 12–128 characters with uppercase, lowercase, number, and symbol. API tokens expire after 15 minutes; web sessions use a 30-minute cookie.

## Verification commands

```powershell
dotnet run --project AttendanceChecks
dotnet run --project AttendanceChecks -- --face-check reference.jpg same-person.jpg other-person.jpg
dotnet run --project AttendanceChecks -- --liveness-check AttendanceChecks/Models/MiniFAS-minifasnet_v2.onnx live.jpg spoof.jpg
```

Read `README.md` for the complete deployment, database migration, MonsterASP, mobile API, and face-provider procedures before production changes.
