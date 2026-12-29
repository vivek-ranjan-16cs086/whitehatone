# Whitehatone

## Local development

### Self-hosted attendance pilot

The Local provider runs YuNet and SFace with OpenCvSharp and runs MiniFASNet-V2
with Microsoft ONNX Runtime in the ASP.NET process. Use a Windows x64 VPS for this
build. Publish the combined host with
`dotnet publish Whitehatone.Web -c Release -o artifacts/vps`. Copy the entire
publish directory to the HTTPS site, including native libraries and FaceModels.
Configure MySQL, JWT settings and persistent data protection keys as described
below. Select `Face__Provider=Local` and `Face__Enabled=true`.

Automatic punches require an enrollment and a site-validated liveness setup.
Leave `Face__LivenessValidated=false` for the pilot and use HR manual attendance.
The CLI evaluates the same passive classifier used by attendance. Run
`dotnet run --project AttendanceChecks -- --liveness-check AttendanceChecks/Models/MiniFAS-minifasnet_v2.onnx live.jpg spoof.jpg`.
The trial threshold of 0.95 incorrectly accepted upstream sample image_F1.jpg
(0.9647). Clock-in and clock-out normally use a low-friction passive frontal
check: face matching and passive liveness without staff head movement. If the
passive check is inconclusive, the server issues an active randomized turn
challenge as a fallback. The final photo and challenge ticket are bound to the
employee, request UUID and punch action. Passive plus conditional active liveness
reduces some replay risk;
it still requires validation against phone screens, prints and video replays. Use independent,
consented captures on the target devices and record false accepts, genuine
rejections and latency before deciding whether to enable unattended punches.
The production settings are Face__LivenessThreshold and Face__LivenessValidated.
For attendance retries, two minutes of continuous unsuccessful camera attempts
trigger an employee-specific cooldown of 2 minutes, then 5, 10 and 60 minutes
after subsequent unsuccessful retry windows. The sequence resets after successful
live verification. Cooldown state is saved in `hr_face_audit` so it survives
refreshes, sign-ins and application restarts.

For the React Native app, run `npm ci` in `mobile`, set
`EXPO_PUBLIC_API_ORIGIN` to your HTTPS server origin, and run `npm start`.
Enroll the account in the web app first. Sign in on the phone and choose Check
in or Check out to capture a photo and send current GPS to the attendance API.
HR manual attendance is available under Operations → Manual attendance and from Attendance reports.

Use the .NET 10 SDK. Run these commands in separate terminals at the solution root.

```powershell
dotnet watch --project Whitehatone.Api
dotnet watch --project Whitehatone.Web
```

MVC runs at http://localhost:5120. The standalone API uses http://localhost:5269/api/v1.
The website opens at sign-in and redirects SuperAdmins to `/dashboard` and other
users to `/attendance`, where they can register their face when required and review
their own attendance by calendar month. Absence counting begins on the explicit
joining date or, when it is missing, the first recorded enrollment or punch date.
Set the same database and signing configuration for both terminals before starting either host.
Register an account through the API, then use its email and password on the website.
Web sessions use a 30-minute cookie. API requests still require a bearer token.
Use a dedicated empty local MySQL database. Before starting the API, set
`ConnectionStrings__Default` to its connection string, `Jwt__Key` to a Base64-encoded
32-byte random key and `Registration__Invite` to a separate random invitation code
of at least 32 characters. Use environment variables or a local secret manager.
In Development only, the first valid registration initializes Identity tables in an empty database.
Provision schema migrations before changing this model or adding unrelated tables.

## API v1

Use HTTPS in production. HTTP is allowed for local development only.
See Whitehatone.Api/Whitehatone.Api.http for JSON examples.

| Route | Access |
| --- | --- |
| POST /api/v1/auth/register | Email, password and invitation code. Returns 204. |
| POST /api/v1/auth/login | Email and password. Returns accessToken, tokenType and expiresIn. |
| GET /api/v1/me | Authorization header with Bearer access token. Returns user ID and email. |

An employee's own pages. The employee is read from the token, and each route answers 403
when its page is switched off for the employee's role under Access Management > Permissions.

| Route | Permission |
| --- | --- |
| GET /api/v1/me/pages | Always. Which of the pages below are switched on. |
| GET /api/v1/attendance/me | Always. The app needs it to start. |
| POST /api/v1/attendance/me/punch-time, punch-location, punch-frames, punches | Record attendance |
| GET /api/v1/attendance/me/history, dashboard | Attendance history |
| GET /api/v1/attendance/me/shift | My shift |
| GET /api/v1/leave/me | My leave: types with balance, requests, holidays |
| POST /api/v1/leave/me | My leave: `{"policyId":1,"startDate":"2027-01-11","endDate":"2027-01-12","reason":"Family event"}` |
| POST /api/v1/leave/me/{id}/cancel | My leave: only a pending request |
| GET /api/v1/salary/me, /salary/me/{id} | My payslips: final ones only |
| GET, PUT /api/v1/account/me | Profile & photo: `{"displayName":"Asha","phone":"9876543210"}` |
| PUT, DELETE /api/v1/account/me/photo | Profile & photo: `{"photo":"<base64 of a 256 x 256 PNG>"}` |

Passwords require 12 to 128 characters with uppercase, lowercase, number and symbol.
Tokens expire after 15 minutes. Registration is disabled when the shared invite is unset.
Remove or rotate the invitation after onboarding. Never embed it in client code.

## Office location picker

In Company Management → Companies, enter the company name and address.
Latitude and longitude are read-only. Use my location fills them after browser
permission on HTTPS or localhost. Without the embedded map, open the company in
Google Maps and paste the full link from the address bar.

Run `WhitehatOne.update.sql` before deploying this version: the application needs
the address and active columns of `hr_offices` and the payroll tables.

## Payroll

Before the first pay day, for each company: add its weekly off in the Holiday
Calendar, its salary rules, and the salary of every employee (Payroll > Salary
Structures). The web host then generates a draft on the last day of the month, or
on Saturday when that day is a Sunday. HR checks and finalises the draft; then
employees see their payslips. The site must be running for this: a sleeping host
generates the draft when it next starts or when Payroll Processing is opened,
within seven days. Later, use Add New. Advances are recovered by monthly instalments.

To enable the embedded picker, enable the Maps JavaScript API in Google Cloud
and set `GoogleMaps__BrowserKey` on the web host. Use a browser key restricted
to the Maps JavaScript API and your approved website origins. The browser
receives this key. Restart the host and select Choose on Google Maps to load Google Maps.
Click a point to set both coordinates and preview the attendance radius.

## Attendance v1

Back up the database before deployment. Run [attendance.sql](attendance.sql) in the
application's Identity database for both first-time attendance setup and upgrades.
It preserves existing employees and job responsibilities. Employees upgraded from the original
schema have no job responsibility assigned until you choose one. New development databases
initialized by registration already include these tables.

1. Assign the existing Identity role `HR` or `SuperAdmin` to a trusted administrator
   through your Identity provisioning process. Sign in again after a role change.
2. Under Operations, create an office and shift. Open Employees and choose Add employee.
   Use a registered email address. Edit an employee from the directory to change their
   name, role, job responsibility, department, designation, office or shift. The linked account stays fixed.
   Use Job Responsibilities to add or rename them. They are labels; access follows the Role.
3. Employees can use `/attendance` with browser location permission over HTTPS
   or localhost. HR can filter `/attendance/reports` by employee and an inclusive
   date range of up to 31 days. No punches does not establish absence.

### Android and iOS integration

Open [Swagger UI](http://localhost:5269/swagger/) on the development API or import
[the OpenAPI document](Whitehatone.Api/openapi-v1.json). The live document is at
`/swagger/v1/swagger.json`. Documentation is enabled in Development or by explicit
`Swagger__Enabled=true` on the API or combined host. Use a reachable HTTPS API
base URL on physical devices. Never ship the registration invitation in an app.

1. POST `/api/v1/auth/login` with email and password. Paste accessToken into
   Authorize or send `Authorization: Bearer <accessToken>`.
2. GET `/api/v1/attendance/me` for the assigned office, shift and today's punches.
3. POST camera frames to `/api/v1/attendance/me/punch-frames` with `requestId`,
   `checkIn`, `frame` (base64 JPEG), and the returned `ticket` while following the
   server's camera prompt. When `ready` is true, POST `/api/v1/attendance/me/punches`
   with the same request UUID and action, final `faceImage`, `captureTicket`,
   and current decimal coordinates.
   Reuse the UUID only when retrying the same action. Read the returned day report:
   a punch with `approval` "Pending" did not match the office radius or the clock-in
   time (`approvalReason`) and counts for the salary only after HR approves it.
4. GET `/api/v1/attendance/me/history?from=2026-12-01&to=2026-12-21` using
   YYYY-MM-DD dates ending no later than today. Use the problem detail for
   rejected punches (400), sign in again on 401 and respect role restrictions (403).

The server uses India time and same-day shifts. Completed sessions exclude breaks.
An open session counts until the current time on that day. After midnight it is
flagged as missing checkout and only completed sessions count. GPS comes from
the device and cannot prove presence against spoofing. No biometric data is
collected. Face verification, kiosk and offline sync are outside this version.

Run `dotnet run --project AttendanceChecks` for in-memory calculation, MVC and
HTTP authorization checks. Validate the schema and GPS on staging before rollout.

## MonsterASP

Only MONSTERASP_FTP_PASSWORD is required in GitHub Actions. IIS owns web.config
after the first deployment. Review any future IIS configuration changes manually.

Production uses an existing database. Back up the destination and import the local
table structure and data into db89632, including all Identity tables and role mappings.
Keep the destination database name. Check table name casing if MySQL is case-sensitive.
Set Database__Password and Jwt__Key in the hosted IIS environment. Use a separate
Base64-encoded 32-byte random signing key for production. Remove any previous
SuperAdmin__Email and SuperAdmin__Password settings from the hosted web.config.
Registration remains disabled unless Registration__Invite is configured separately.

CI tests the application against temporary MySQL. Deployments compare file hashes
and delete only matching previously deployed files absent from the package. Use the
manual verification option after changing published files directly on the server.

## Employee profiles and face verification

Run the complete attendance.sql in the existing Identity database before updating either host.
The hr_employee_details table stores HR contact information, employee codes, dates and
optional face enrollment. Existing accounts start without enrollment. In Operations,
open Employees and add or edit an employee using their registered email.

Local face matching is the default on Windows x64. No AWS account is required.
Enrollment is optional. Set Face__Enabled=false to disable verification, which blocks
punches for already enrolled employees. The server must support OpenCvSharpExtern,
the Visual C++ x64 runtime and native inference. Publish the FaceModels directory
with the application. Use HTTPS for browser camera access. In the employee editor,
choose Open camera, capture the employee with consent, confirm consent and save.
On My attendance, take a new photo for each punch and grant location access.

For separate Web and API processes configure both hosts with the
same durable ASP.NET Core Data Protection key ring and application name.
Set DataProtection__SharedDirectory to the same private writable directory outside
the web root on both hosts to opt into the shared Whitehatone key ring. Switching
rings can sign out existing users. Restrict filesystem access, encrypt the storage and
back up the keys separately from the database. A single combined host also needs
persistent keys across deployments. Losing keys requires re-enrollment.

Only for AWS deployments, explicitly set Face__Provider=AWS, Face__Region to the
chosen region and Face__Enabled=true on both hosts.
Use the AWS SDK credential chain with permission for rekognition:DetectFaces and
rekognition:CompareFaces. Keep credentials on the server. Verify configuration with
consenting test users before enabling production enrollment. Do not log request bodies.

HR confirms recorded consent before uploading a reference JPEG or PNG up to 2 MB.
The application stores an encrypted reference, enrollment timestamp and administrator ID.
Use Remove enrollment and save to clear that record. Check your retention and backup
procedures separately. Only the AWS provider sends images to AWS.
The application does not save the submitted punch photo in the attendance database.

For enrolled employees, both check-in and check-out require a match. The API profile
returns faceRequired. Send faceImage as base64 without a data URL prefix in the punch JSON.
A failed provider or missing reference decryption key blocks verification. Provide a
human review and alternate attendance process for failed matches. Do not automatically
make payroll or disciplinary decisions from a failed match. Evaluate thresholds locally before use. OpenCV uses a cosine threshold of 0.50.
AWS uses 99 percent similarity. Neither matcher detects replay or proves liveness.
The local models and licenses come from [OpenCV Zoo](https://github.com/opencv/opencv_zoo/tree/48b10fa505aeb51fbd127fc60a5c660040e823b7/models).
To test with authorized photos on Windows, run
`dotnet run --project AttendanceChecks -- --face-check reference.jpg same-person.jpg other-person.jpg`.
See [CompareFaces](https://docs.aws.amazon.com/rekognition/latest/APIReference/API_CompareFaces.html)
and [Face Liveness](https://docs.aws.amazon.com/rekognition/latest/dg/face-liveness.html).
# Self-hosted DeepFace attendance

Use Python 3.11 or 3.12 in a dedicated virtual environment. From `face-service`, install
`python -m pip install -r requirements.txt`. Set `FACE_SERVICE_TOKEN` to a random
secret of at least 32 ASCII characters using the host secret store. Start
`python -m uvicorn app:app --host 127.0.0.1 --port 8100`. DeepFace uses SFace
with the OpenCV detector. Provision the model cache before serving employees
and retain the applicable notices for the model weights and dependencies.

In both the web and API hosts set `Face__Provider=DeepFace`, `Face__Enabled=true`,
`Face__ServiceUrl=http://127.0.0.1:8100/v1/embedding` and `Face__ServiceToken`
to the same secret. Use HTTPS when the inference host is remote. Configure
a durable, access-controlled shared data protection key directory using
`DataProtection__SharedDirectory` on both ASP.NET hosts before enrolling anyone.
Changing key rings or providers requires a migration or fresh enrollment.
Retain the old keys and enrollments until the migration is approved. The web
health endpoint reports configuration availability, not inference readiness.
Test enrollment, a genuine match and a different-person rejection before rollout.

The Python process accepts images in memory and returns a 128-value embedding.
Only the account-scoped encrypted enrollment is stored in the attendance database.
Keep request and response body logging disabled for biometric traffic, including
at reverse proxies. This provider performs face matching without liveness testing.

Capture consent before enrollment. Employees can withdraw it from My attendance,
and HR can remove enrollment from the employee record on departure. Withdrawal
deletes the active template immediately. Set a backup expiry period under your
organization's retention policy and reapply deletions when restoring backups.
Attendance history is retained separately.

Apply the `hr_manual_entries` table definition in `attendance.sql` before using
the fallback. HR or a SuperAdmin can open Attendance reports, select Record manual
attendance, identify the employee, and enter a reason. The server records the
current time, approving account and reason. Report rows label these punches manual.

