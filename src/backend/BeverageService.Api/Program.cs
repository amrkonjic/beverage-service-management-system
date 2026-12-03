using BeverageService.Infrastructure.Persistence;
using BeverageService.Api.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.

builder.Services.AddControllers();
var connectionString = builder.Configuration.GetConnectionString("Bsms");
builder.Services.AddDbContext<BsmsDbContext>(options =>
{
    if (string.IsNullOrWhiteSpace(connectionString))
    {
        throw new InvalidOperationException(
            "The database connection string is missing. Configure ConnectionStrings__Bsms.");
    }

    options.UseNpgsql(connectionString);
});
var guestTokenService = new GuestTokenService(builder.Configuration);
builder.Services.AddSingleton(guestTokenService);
builder.Services.AddScoped<GuestOrderingService>();
builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.MapInboundClaims = false;
        options.TokenValidationParameters = guestTokenService.CreateValidationParameters();
    });
builder.Services.AddAuthorization();
// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi();

var app = builder.Build();

// Configure the HTTP request pipeline.
app.MapGet("/", () => "Beverage Service API radi.");

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();

    await using var scope = app.Services.CreateAsyncScope();
    var dbContext = scope.ServiceProvider.GetRequiredService<BsmsDbContext>();
    await dbContext.Database.MigrateAsync();
    var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>()
        .CreateLogger(nameof(DevelopmentDataSeeder));
    await DevelopmentDataSeeder.SeedAsync(dbContext, logger);
}

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

app.Run();
