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

Only MONSTERASP_FTP_PASSWORD is required in GitHub Actions. IIS owns web.config
after the first deployment. Review any future IIS configuration changes manually.

After deployment finishes, run `python .github/setup_monsterasp.py` locally with Python 3.12.
Enter the production email, FTP password, MySQL password and a new administrator password.
Run only over a trusted connection. The setup restarts the site and uses encrypted FTP.
It stores the database password and a generated JWT key in the hosted IIS web.config.
Limit hosting and FTP access. Existing accounts are never promoted or reset.

The script verifies the SuperAdmin role over HTTPS and removes temporary seed settings.
If interrupted, check web.config and remove SuperAdmin__Email and SuperAdmin__Password.
Registration remains disabled unless Registration__Invite is configured separately.

CI tests the application against temporary MySQL. Deployments compare file hashes
and delete only matching previously deployed files absent from the package. Use the
manual verification option after changing published files directly on the server.