using BeverageService.Infrastructure.Persistence;
using BeverageService.Api.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using System.Text;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.

builder.Services.AddControllers();
builder.Services.AddProblemDetails();
builder.Services.AddDbContext<BsmsDbContext>((serviceProvider, options) =>
{
    var connectionString = serviceProvider
        .GetRequiredService<IConfiguration>()
        .GetConnectionString("Bsms");
    if (string.IsNullOrWhiteSpace(connectionString))
    {
        throw new InvalidOperationException(
            "The database connection string is missing. Configure ConnectionStrings__Bsms.");
    }

    options.UseNpgsql(connectionString);
});
builder.Services.AddOptions<GuestTokenOptions>()
    .BindConfiguration(GuestTokenOptions.SectionName)
    .Validate(
        options => Encoding.UTF8.GetByteCount(options.SigningKey ?? string.Empty) >= 32,
        "Guest:SigningKey must contain at least 32 UTF-8 bytes. Set it with dotnet user-secrets.")
    .Validate(
        options => options.PreOrderTokenMinutes > 0,
        "Guest:PreOrderTokenMinutes must be greater than zero.")
    .Validate(
        options => options.SessionTokenHours > 0,
        "Guest:SessionTokenHours must be greater than zero.")
    .ValidateOnStart();

builder.Services.AddSingleton<TimeProvider>(TimeProvider.System);
builder.Services.AddSingleton<GuestTokenService>();
builder.Services.AddScoped<GuestOrderingService>();
builder.Services
    .AddAuthentication(options =>
    {
        options.DefaultAuthenticateScheme = GuestTokenService.AuthenticationScheme;
        options.DefaultChallengeScheme = GuestTokenService.AuthenticationScheme;
    })
    .AddJwtBearer(GuestTokenService.AuthenticationScheme, _ => { });
builder.Services.AddOptions<JwtBearerOptions>(GuestTokenService.AuthenticationScheme)
    .Configure<IOptions<GuestTokenOptions>>((jwtOptions, guestOptions) =>
    {
        jwtOptions.MapInboundClaims = false;
        jwtOptions.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(
                Encoding.UTF8.GetBytes(guestOptions.Value.SigningKey)),
            ValidateIssuer = true,
            ValidIssuer = GuestTokenService.Issuer,
            ValidateAudience = true,
            ValidAudience = GuestTokenService.Audience,
            ValidateLifetime = true,
            RequireExpirationTime = true,
            ClockSkew = TimeSpan.FromSeconds(30)
        };
    });
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy(GuestTokenService.AuthorizationPolicy, policy =>
    {
        policy.AddAuthenticationSchemes(GuestTokenService.AuthenticationScheme);
        policy.RequireAuthenticatedUser();
        policy.RequireClaim(GuestTokenService.TableIdClaim);
    });
});
// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi();

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();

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

public partial class Program
{
}
