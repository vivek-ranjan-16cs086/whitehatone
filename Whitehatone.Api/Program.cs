using Whitehatone.Endpoints;

var builder = WebApplication.CreateBuilder(args);
builder.AddWhitehatApi();

var app = builder.Build();
await app.SeedSuperAdminAsync();

app.UseRouting();
app.UseWhitehatApi();

app.Run();
