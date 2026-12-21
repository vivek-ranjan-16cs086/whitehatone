# Whitehatone

## Local development

Install the .NET 10 SDK. Open two terminals in the folder containing Whitehatone.sln.

### Terminal 1 — API

```powershell
dotnet watch --project Whitehatone.Api
```

Check the [sample forecast endpoint](http://localhost:5269/api/weatherforecast).

### Terminal 2 — MVC website

```powershell
dotnet watch --project Whitehatone.Web
```

Open the [website](http://localhost:5120).

Each watcher applies supported code changes automatically. Press Ctrl+C in either terminal to stop only that application.

## MonsterASP deployment

Rotate the hosting password and save it under Settings → Secrets and variables → Actions as
`MONSTERASP_FTP_PASSWORD`. Run the Whitehatone workflow on main from the Actions tab.
Pull requests build and check both routes. Pushes to main also upload the package to
`/wwwroot` over explicit FTPS. A missing password skips the upload with a warning.

The single-site publish compiles the API controllers and forecast model into the MVC host.
It uses the Web startup and configuration. Register future API services in both hosts using
shared registration code. The standalone API remains available for local development.

Verify https://whitehatone.tryasp.net/ and https://whitehatone.tryasp.net/api/weatherforecast
after deployment. Uploads overwrite matching files and leave unrelated files in place.
If interrupted, rerun the workflow and check for a leftover app_offline.htm in wwwroot.
