# Whitehatone

## Local development

Use the .NET 10 SDK. Run these commands in separate terminals at the solution root.

```powershell
dotnet watch --project Whitehatone.Api
dotnet watch --project Whitehatone.Web
```

MVC runs at http://localhost:5120. The standalone API uses http://localhost:5269/api/v1.
The website opens at sign-in and redirects authenticated users to `/dashboard`.
Set the same database and signing configuration for both terminals before starting either host.
Register an account through the API, then use its email and password on the website.
Web sessions use a 30-minute cookie. API requests still require a bearer token.
Use a dedicated empty local MySQL database. Before starting the API, set
`ConnectionStrings__Default` to its connection string, `Jwt__Key` to a Base64-encoded
32-byte random key and `Registration__Invite` to a separate random invitation code
of at least 32 characters. Use environment variables or a local secret manager.
The first valid registration or login attempt initializes Identity tables in an empty database.
Provision schema migrations before changing this model or adding unrelated tables.

## API v1

Use HTTPS in production. HTTP is allowed for local development only.
See Whitehatone.Api/Whitehatone.Api.http for JSON examples.

| Route | Access |
| --- | --- |
| POST /api/v1/auth/register | Email, password and invitation code. Returns 204. |
| POST /api/v1/auth/login | Email and password. Returns accessToken, tokenType and expiresIn. |
| GET /api/v1/me | Authorization header with Bearer access token. Returns user ID and email. |

Passwords require 12 to 128 characters with uppercase, lowercase, number and symbol.
Tokens expire after 15 minutes. Registration is disabled when the shared invite is unset.
Remove or rotate the invitation after onboarding. Never embed it in client code.

## MonsterASP

Enable HTTPS and verify the certificate for whitehatone.tryasp.net before sending credentials.
Set these GitHub Actions repository secrets and rerun the workflow on main.

* MONSTERASP_FTP_PASSWORD authenticates the FTPS deployment.
* MONSTERASP_DB_PASSWORD holds the rotated password for the hosting-only MySQL account.
* JWT_KEY holds a unique Base64-encoded random signing key. Generate with `openssl rand -base64 32`.
* REGISTRATION_INVITE enables account creation. Generate separately with `openssl rand -hex 32`.

The deployment job writes IIS environment variables into its temporary web.config after artifact
download. Restrict FTP and hosting file access. Missing database or signing secrets disable the API
(503 over HTTPS). Rotate JWT_KEY to invalidate all issued tokens.

Pushes to main run a Release build and exercise the combined site against temporary MySQL.
After checks pass, FTPS uploads the combined site to /wwwroot. The website is offline during upload.
A failed or interrupted deployment may require a rerun and removal of a leftover app_offline.htm.

The first deployment records file hashes on the server. Later runs upload only changed files
and web.config. If files are manually edited or removed on MonsterASP, use Run workflow
with **Upload all files even if unchanged** to restore the full published package.
Files absent from the new package are left on the server.
