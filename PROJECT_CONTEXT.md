# WhitehatOne Project Context

## Purpose

WhitehatOne is an ASP.NET Core 10 HR and attendance platform with a web admin portal, a standalone API, a React Native mobile client, and optional face-verification services. Its modules are Dashboard, Company Management, Access Management, Employees, Attendance, Leave & Holidays, Payroll, Performance Management, and Reports; see "Agreed WhitehatOne structure" for what is already built. Tasks, recruitment, HR requests, and the activity log were removed; do not add them back unless asked.

## Repository layout

- `Whitehatone.Web/` — ASP.NET Core MVC website and admin portal. Views are Razor `.cshtml` files; static assets are under `wwwroot/`.
- `Whitehatone.Api/` — standalone REST API v1, authentication, OpenAPI/Swagger, and API configuration.
- `Whitehatone.Endpoints/` — shared attendance/access endpoint and data-layer code used by the hosts.
- `mobile/` — React Native/Expo application for employee check-in and check-out.
- `face-service/` — optional Python DeepFace embedding service.
- `AttendanceChecks/` — executable checks and tests for attendance, authorization, face matching, and liveness.
- `WhitehatOne.complete.sql` — the complete database in one file. **Running it deletes all WhitehatOne data every time**; only Super Admin accounts stay. It then creates every table and adds the default modules. Back up the database first. For a database in use, run the update file instead.
- `WhitehatOne.update.sql` — adds what is new since then to a database in use. It deletes nothing and can be run again. Every new table goes into both files.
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

Employees must have an office and shift. The web and mobile flows send attendance actions with current GPS. Enrolled employees require face matching for check-in and check-out. The employee sees no list of checks. The face and live checks run first and must pass. Then the captured photo is scanned from the bottom to the top of the head for 3–5 seconds while the location and time are checked. When both match, the punch is approved automatically (green result). Otherwise it is stored with a `hr_punch_reviews` row and HR approves or rejects it under Pending approvals on the dashboard or in the mobile app (`/api/v1/attendance/approvals`; attendance Approve right, never one's own unless Super Admin). A waiting punch is shown to the employee but is paid only once approved; a rejected one does not count (`PunchReviews.cs`). Location and face matching reduce risk but do not prove physical presence or prevent every replay attack; validate against the target devices and retain a manual HR fallback.

Local Windows x64 face verification is the default and uses OpenCV/SFace plus MiniFASNet-V2 liveness components. The optional DeepFace service runs from `face-service` on port `8100`. AWS Rekognition is another supported provider. Keep face images and request bodies out of logs, obtain consent before enrollment, protect encrypted enrollment data and Data Protection keys, and provide a human review path for failed matches.

Important configuration includes `Face__Enabled`, `Face__Provider`, `Face__LivenessValidated`, `Face__LivenessThreshold`, `Face__ServiceUrl`, `Face__ServiceToken`, `ConnectionStrings__Default`, `Jwt__Key`, and `Registration__Invite`. Production must use HTTPS and durable, restricted Data Protection keys.

## Admin UI standards

- List modules only in the sidebar, grouped and limited to the signed-in user’s permissions. Do not repeat them as tiles or shortcuts on the dashboard.
- Keep modules compact and focused. Each CRUD module has separate `Add.cshtml`, `Edit.cshtml`, and `List.cshtml` views and separate routes/actions.
- `List` is the main page: title/breadcrumb, compact toolbar, Add New link, readable responsive table, search, pagination, and compact export/column controls only where useful. Follow the provided Laravel module pattern: shared admin layout, page title, module stylesheet, breadcrumb, content card, and table/list content.
- For server-side tables, use an AJAX endpoint, processing state, pagination, sortable columns, and clear empty/loading states. Keep action columns non-sortable.
- `Add` and `Edit` contain only the focused form plus Save and Cancel/Back to List actions.
- Put Edit and Delete actions on list rows. Show active/inactive status clearly and provide concise status actions where supported.
- All delete and active/inactive mutations require the shared `HrUI.confirm` dialog in `Whitehatone.Web/wwwroot/js/management-ui.js`. Do not use native `confirm()` or a separate delete page.
- Preserve server authorization, antiforgery protection, validation, and record/history safeguards. A cancelled confirmation must not mutate data.
- Do not underline links, including hover and focus states. Keep visible keyboard focus outlines.
- Use a 5px border radius for all cards, tables, buttons, inputs, dropdowns, badges, modals, and other rounded UI elements. Keep the radius consistent across the module.
- WhitehatRealty screenshots are workflow/simplicity references only; retain WhitehatOne branding.

### Shared module visual standard

Use the provided WhitehatRealty list screenshot as the layout reference for every module. All modules must use the same shared spacing, sizing, controls, and interaction pattern; only the module title, fields, columns, and icons may change.

- Use the shared admin shell: sidebar, top bar, page background, content width, and header spacing.
- Use one consistent page header with the module title on the left and Dashboard → Module → List breadcrumb buttons on the right. Its padding is `12px` top and bottom and `14px` left and right on every List, Add, Edit, and View page. New modules must use the shared `_PageHeader` partial (`.page-header` in `management-ui.css`) and must not set their own header padding.
- Inputs, selects, and textareas have no box shadow and no outline, also when focused; the focused field only changes to a border in the brand colour.
- Every Add/Edit form uses the shared `admin-form` and `admin-fields` classes: two fields in a row, and one below 576px. Headings, notes, and textareas with 3 lines take a full row (`admin-field-full` for any other field). Put fields that belong together next to each other, and do not add a layout per module. A field that refers to another record is one searchable dropdown (`combo` in `access.js`), never a search box beside a value box.
- Use one consistent content card below the header with the same padding and vertical spacing.
- Use the same compact toolbar order: rows-per-page selector, Copy, Excel, PDF, Print, CSV, Column visibility, optional date/filter controls, search, then Add New aligned to the right.
- Use the same search control dimensions, icon treatment, placeholder style, and spacing. The placeholder should identify the current module, for example `Search videos...`.
- Use the same Add New button style, icon, height, padding, color, and position in every List page.
- Use the same table style: responsive bordered table, consistent header height, cell padding, column alignment, sort indicators, row height, and action-column width.
- Use consistent row actions: small `24px` icon buttons with a `12px` icon, the brand colour for View/Edit and red for Delete, with no text buttons beside them except decisions such as Approve and Reject. Role permissions are opened from the Permissions page, not from the Roles list. Status and secondary labels use the same compact button/badge sizing throughout the application.
- Use the same hover, focus, disabled, loading, empty, pagination, and confirmation behavior in every module.
- Keep all cards, controls, table elements, buttons, inputs, dropdowns, badges, and modals at exactly `5px` border radius.
- Do not create module-specific spacing, button variants, search styles, radius values, or table layouts unless an accessibility or data-format requirement makes it necessary.

### Shared delete confirmation popup

Every Delete action must open the same shared confirmation popup shown in the provided reference. Do not submit or delete anything before confirmation.

- Dim the complete page behind the modal with a consistent overlay.
- Center a white confirmation modal with the shared width, padding, spacing, shadow, and 5px border radius.
- Show the question-mark icon, the title `Remove?`, and the message `Are you sure to delete this item?`.
- Use the same two buttons in the same order: brand-coloured `Yes, delete it!` followed by red `Cancel`.
- Keep visible keyboard focus on the confirmation action and support Escape/clicking Cancel to close without changing data.
- Only `Yes, delete it!` may submit the authorized, antiforgery-protected delete request.
- Reuse the shared `HrUI.confirm` implementation and its styling in `Whitehatone.Web/wwwroot/js/management-ui.js`; do not use native browser `confirm()` or create module-specific confirmation dialogs.

### Standard module structure

For each new or substantially changed CRUD module, use:

```text
Views/Module/List.cshtml
Views/Module/Add.cshtml
Views/Module/Edit.cshtml
wwwroot/css/module.css       # module-specific styles only
wwwroot/js/module.js         # module-specific behavior only
```

The List view is the module entry point and contains the title/breadcrumb, compact Add New action, and list table. Add and Edit are separate focused pages, never modal or side-panel editors. Use separate List, Add, Edit, save, update, delete, and status-change actions/routes as appropriate. Adapt the Laravel example’s workflow and compactness to ASP.NET MVC/Razor conventions and the shared project layout.

## HR simplification direction

The HR area should follow the inspected WhitehatRealty `Backend` reference at `C:\Users\dell\Desktop\whitehat realty\Backend`: a small admin shell, a dashboard, focused module pages, and simple authorization screens. Do not expose a large collection of complex or low-value modules merely because the underlying system can support them.

- Keep only modules that support a real day-to-day HR workflow. Consolidate overlapping modules and remove or hide unused, duplicate, experimental, or confusing features from navigation.
- Follow the reference’s simple pattern: Dashboard, business modules, and authorization. Use plain business names and only the navigation groups of the agreed structure below. Do not scatter related functions across many menus.
- Make the dashboard and navigation role-aware: users see only the modules and actions permitted by their role.
- Keep the Employees menu to **Employees**, **Job Responsibilities** and **Asset Inventory** (at most 3–4 entries, besides Onboarding and Offboarding). Everything else about a person (reporting manager, documents, contacts, transfers, promotions, devices, assets, recent attendance) is a section of the employee page opened with the eye button. Row actions there are View, Edit, and Delete only, and the list shows only the few columns needed to find a person.
- Keep each module focused on one job: list records, add/edit a record, and perform the few relevant actions. Avoid dense dashboards, unnecessary statistics, long explanatory text, multi-purpose screens, and competing controls.
- Prefer sensible defaults and short forms. Hide advanced fields and actions unless they are needed by the current role or workflow.
- Use the same List/Add/Edit layout, toolbar, search, spacing, buttons, table, 5px radius, and delete confirmation popup defined in this document for every HR module.

The reference module convention is one folder/module with separate `list`, `add`, and `edit` views. Apply the same convention in Razor using `List.cshtml`, `Add.cshtml`, and `Edit.cshtml`, with one focused controller area per module. Use AJAX/server-side list loading where the dataset can grow, as in the reference’s DataTables lists.

### Agreed WhitehatOne structure

At most two levels. The SQL file adds all of these modules by default, in this order. A page that is still to be built opens with a note that it has no screens yet.

| Module | Pages | State |
| --- | --- | --- |
| Dashboard | (single page) | Available |
| Company Management | Companies, Departments, Company Policies | Available |
| Access Management | Modules, Roles, Permissions | Available |
| Employees | Employee Directory, Job Responsibilities, Asset Inventory, Onboarding, Offboarding | Onboarding and Offboarding to be built |
| Attendance | Attendance Records, Shifts & Rosters, Attendance Requests, Attendance Settings | Attendance Settings and rosters to be built |
| Leave & Holidays | Leave Management, Leave Policies, Holiday Calendar | Available |
| Payroll | Salary Structures, Payroll Processing, Salary Advances, Reimbursements & Adjustments | Available |
| Performance Management | Goals & KPIs, Performance Reviews, Appraisals | To be built |
| Reports | HR Reports, Attendance & Leave Reports, Payroll Reports | To be built |

Leave rules (`Endpoints/Leave.cs`): balances are always calculated from the policy, manual adjustments, and requests, never stored. Leave types, holidays and weekly offs belong to one company or to all companies (stored as "WhitehatOne"). A leave type of a company replaces the shared one of the same name, and used days are counted by name, so balances survive the change. Holidays and weekly offs are not counted as leave or absence. The Edit tick on Leave Management covers approving, rejecting, and cancelling; only a Super Admin may decide their own leave. Every employee has My leave. Attendance must keep working when the leave tables are missing.

Payroll rules (`Endpoints/Salary.cs`, pages under `/salary`): each company has its own salary rules. `SalaryDay` generates the draft payroll of every company on the last day of the month, or on the Saturday before when that is a Sunday, and catches up for a week. HR checks the draft and finalises it; only then do employees see their payslips and do salaries, entries and advances of that month lock. Advances are recovered by monthly instalments, never more than the salary covers. Nobody but a Super Admin changes their own salary. PF, ESI and tax rates are entered by the company, never assumed.

Asset rules (`Endpoints/Assets.cs`, pages under `/assets`): Asset Inventory is one module with the tabs Assets and Allocation & Return. An asset has at most one open allocation; its status Allocated is set only by allocating and cleared only by the return, which also records the condition. Create covers adding and allocating, Edit covers editing and returning. An asset with history is retired, not deleted. The employee page shows the allocations of that person. The former per-employee list (`asset-records`) was moved into the inventory by the update SQL file.

My account stays last for profile, photo, password, and the manager's own attendance. Closely related pages share one sidebar entry and appear as tabs on it (`NavigationLink.Tabs`, `_ModuleTabs`), for example Daily attendance and Calendar. Create a separate page only for a genuinely independent workflow.

### Simple role management

Role management should follow the reference’s compact **Modules** and **Operations** authorization screens and must be understandable to a non-technical administrator:

- Maintain a short module registry containing the display name, navigation group, URL, icon, and sort order. Do not expose technical controller or route names.
- Provide one compact Operations/Permissions screen where an administrator selects a role and assigns module actions in a grouped matrix.
- The permission matrix has only the columns **All**, **View**, **Create**, **Edit**, and **Delete**, in equal centered columns with one box per cell and a dash where an action does not exist. Do not add Approve or Export columns. Each heading has its box directly below it, each group row has a box per column, and module names are indented under their group. SuperAdmin is never listed in the role dropdown and is the only system role; no other role can be protected.
- The brand colours were chosen by the owner (`radius.css`): one flat dark blue `#0C1C66` (`--brand`) everywhere, no gradients and no brighter blue, with a darker shade `#070F3C` (`--brand-dark`) only for the profile at the top of the sidebar, and a white top bar with the logo in the brand blue, and red `#D71920` (`--red`, white text) as the accent: menu button, account box, open sidebar icon and the current breadcrumb. Lighter areas are pale tints of the same blue. No yellow, amber or green, except the green result of an automatically approved clock-in or clock-out, which the owner asked for. Attendance states: present dark blue with white text, late, half day and pending pale blue, leave blue-grey, absent red. The mobile app uses the same colours.
- Active or inactive is always one `Active` checkbox on forms, stored as true or false, never a dropdown.
- An employee has one **Role**, chosen on the employee form from the roles of Access Management. The former "job role" is only a label and is always shown as **Job responsibility**.
- A shift has a clock-in time (from and until); a shift saved without one accepts clock-in from its start until 30 minutes later. The first clock-in of a day outside it waits for HR approval on web and mobile; clock-out and returning from a break are not limited. HR adds missed entries from the dashboard (Add entry) with the actual time and a reason.
- The employee's own pages (record attendance, history, shift, leave, payslips, profile and photo) are the first group of the Permissions screen, with only a View tick. They are on for every role, new ones included; only a switched-off page is stored, as permission `own-…/Off` (`PermissionCatalog.OwnPages`, `[OwnPage]`, `HttpContext.Owns`). They are not rows in Modules. Password is always available. Each own page also has an API under `/api/v1/…/me` (`EmployeeApi.cs`) with the same check, read on every request; `OwnPageApi` in HttpChecks fails when a new route is not covered.
- Employee IDs are generated on save as `EMP-` and five digits and are never typed in. Existing IDs are kept.
- **Companies** are the former Branches & Locations (`hr_offices`): name, address, attendance location and radius. There is no separate companies or branches page. Departments and policies refer to a company by name and follow a rename. The internal company tag (`hr_employee_companies`, "WhitehatOne") still links employees to roles, leave policies and holidays and is not shown as a company.
- The latitude and longitude of a company are read-only and come only from Use my location, with a loader over the fields until they are filled (the owner removed Google Maps). An inactive company keeps its employees and their attendance but takes nobody new.
- Sidebar links fill the full width: no outer gap and no rounded corners.
- Sidebar names stay on one line. Long names have a shorter label for the sidebar only (`ShortNames` in `DashboardNavigation`), and the groups Employees, Attendance and Payroll are shown there with "Management" (`GroupLabel`); the full name remains in modules, permissions and page titles.
- Provide Select all / Clear all per module/group and a concise summary of selected permissions.
- Make role assignment simple from the employee/user record: choose one clear role from a searchable select, show the current role, and save explicitly.
- Save the complete permission set transactionally and validate every role/module/action combination server-side.
- Keep SuperAdmin/system permissions protected from accidental modification. Require the shared confirmation popup before deleting a role or changing sensitive access.
- Enforce permissions server-side on every route and mutation; hiding a menu item is not authorization.

## API essentials

- `POST /api/v1/auth/register` — registration with email, password, and invitation code.
- `POST /api/v1/auth/login` — returns a bearer token.
- `GET /api/v1/me` — authenticated profile.
- `GET /api/v1/attendance/me` — assigned office, shift, and today’s punches.
- `POST /api/v1/attendance/me/punch-frames` and `/punches` — camera verification and punch submission.
- `GET /api/v1/attendance/approvals` and `POST /api/v1/attendance/approvals/{id}` — waiting punches and the decision (attendance Approve right).
- `GET /api/v1/attendance/me/history?from=YYYY-MM-DD&to=YYYY-MM-DD` — employee history.

Passwords require 12–128 characters with uppercase, lowercase, number, and symbol. API tokens expire after 15 minutes; web sessions use a 30-minute cookie.

## Verification commands

```powershell
dotnet run --project AttendanceChecks
dotnet run --project AttendanceChecks -- --face-check reference.jpg same-person.jpg other-person.jpg
dotnet run --project AttendanceChecks -- --liveness-check AttendanceChecks/Models/MiniFAS-minifasnet_v2.onnx live.jpg spoof.jpg
```

Read `README.md` for the complete deployment, database migration, MonsterASP, mobile API, and face-provider procedures before production changes.
