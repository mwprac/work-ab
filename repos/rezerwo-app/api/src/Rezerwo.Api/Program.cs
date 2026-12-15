using Rezerwo.Api.Access;
using Rezerwo.Api.Billing;
using Rezerwo.Api.Bookings;
using Rezerwo.Api.Infrastructure;
using Rezerwo.Api.Infrastructure.DevAuth;
using Rezerwo.Api.Pricing;
using Rezerwo.Api.Rooms;
using Rezerwo.Api.Maintenance;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSingleton<TimeProvider>(TimeProvider.System);
builder.Services.AddSingleton<Db>();
builder.Services.AddSingleton<PricingService>();
builder.Services.AddSingleton<BookingService>();
builder.Services.AddSingleton<AccessService>();
builder.Services.AddSingleton<BillingMgr>();
builder.Services.AddSingleton<MaintenanceService>();
builder.Services.AddSingleton<WeeklyBookingCounter>();
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddDevAuthentication(builder.Environment);
if (builder.Environment.IsDevelopment())
    builder.Services.AddCors(options =>
        options.AddPolicy("LocalFrontend", policy =>
            policy
                .WithOrigins("http://localhost:3000", "http://localhost:3001")
                .AllowAnyHeader()
                .AllowAnyMethod()
        )
    );
var app = builder.Build();
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<Db>();
    await db.MigrateAsync();
    await db.SeedAsync(scope.ServiceProvider.GetRequiredService<TimeProvider>());
}
if (app.Environment.IsDevelopment())
    app.UseCors("LocalFrontend");
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.Run();

public partial class Program { }
