using Whitehatone.Endpoints;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddControllers().AddApplicationPart(typeof(EnrollmentCameraController).Assembly);
builder.Services.AddMemoryCache();
builder.AddWhitehatApi();

var app = builder.Build();

app.UseRouting();
app.UseWhitehatApi();

app.MapControllers();
app.Run();
