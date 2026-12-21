# Whitehatone

## Local development

Install the .NET 10 SDK. Open two terminals in the folder containing Whitehatone.sln.

### Terminal 1 — API

```powershell
dotnet watch --project Whitehatone.Api
```

Check the [sample forecast endpoint](http://localhost:5269/weatherforecast).

### Terminal 2 — MVC website

```powershell
dotnet watch --project Whitehatone.Web
```

Open the [website](http://localhost:5120).

Each watcher applies supported code changes automatically. Press Ctrl+C in either terminal to stop only that application.
