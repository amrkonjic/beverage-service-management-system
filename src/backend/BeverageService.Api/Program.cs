using BeverageService.Infrastructure.Persistence;
using BeverageService.Infrastructure.Identity;
using BeverageService.Infrastructure.Auditing;
using BeverageService.Api.Services;
using BeverageService.Api.Hubs;
using System.IdentityModel.Tokens.Jwt;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using System.Text;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.

builder.Services.AddControllers();
builder.Services.AddProblemDetails();
builder.Services.AddSignalR();
builder.Services.AddSingleton<IUserIdProvider, EmployeeUserIdProvider>();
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
builder.Services.AddOptions<RowLockOptions>()
    .BindConfiguration(RowLockOptions.SectionName)
    .Validate(
        options => options.LockTimeoutMilliseconds > 0,
        "Database:RowLocks:LockTimeoutMilliseconds must be greater than zero.")
    .ValidateOnStart();

builder.Services.AddSingleton<
    IValidateOptions<EmployeeTokenOptions>,
    EmployeeTokenOptionsValidator>();
builder.Services.AddOptions<EmployeeTokenOptions>()
    .BindConfiguration(EmployeeTokenOptions.SectionName)
    .Validate(
        options => Encoding.UTF8.GetByteCount(options.SigningKey ?? string.Empty) >= 32,
        "Employee:SigningKey must contain at least 32 UTF-8 bytes. Set it with dotnet user-secrets.")
    .Validate(
        options => options.TokenHours > 0,
        "Employee:TokenHours must be greater than zero.")
    .ValidateOnStart();

builder.Services
    .AddIdentityCore<Employee>(options =>
    {
        options.Lockout.AllowedForNewUsers = true;
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
    })
    .AddRoles<IdentityRole<Guid>>()
    .AddEntityFrameworkStores<BsmsDbContext>()
    .AddSignInManager();

builder.Services.AddSingleton<TimeProvider>(TimeProvider.System);
builder.Services.AddSingleton<GuestTokenService>();
builder.Services.AddSingleton<EmployeeTokenService>();
builder.Services.AddScoped<AuditTrailWriter>();
builder.Services.AddScoped<RowLocks>();
builder.Services.AddScoped<GuestOrderingService>();
builder.Services.AddScoped<EmployeeAuthenticationService>();
builder.Services.AddScoped<WaiterWorkflowService>();
builder.Services.AddScoped<ManagerInterventionService>();
builder.Services.AddScoped<ManagerOperationsService>();
builder.Services.AddScoped<SessionWorkflowService>();
builder.Services.AddScoped<IStaffNotifier, StaffNotifier>();
builder.Services
    .AddAuthentication(options =>
    {
        options.DefaultAuthenticateScheme = GuestTokenService.AuthenticationScheme;
        options.DefaultChallengeScheme = GuestTokenService.AuthenticationScheme;
    })
    .AddJwtBearer(GuestTokenService.AuthenticationScheme, _ => { })
    .AddJwtBearer(EmployeeTokenService.AuthenticationScheme, _ => { });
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
builder.Services
    .AddOptions<JwtBearerOptions>(EmployeeTokenService.AuthenticationScheme)
    .Configure<IOptions<EmployeeTokenOptions>, TimeProvider>(
        (jwtOptions, employeeOptions, timeProvider) =>
        {
            jwtOptions.MapInboundClaims = false;
            jwtOptions.Events = new JwtBearerEvents
            {
                OnMessageReceived = context =>
                {
                    if (context.Request.Path.StartsWithSegments("/hubs/staff")
                        && context.Request.Query.TryGetValue("access_token", out var accessToken))
                    {
                        context.Token = accessToken.ToString();
                    }

                    return Task.CompletedTask;
                }
            };
            jwtOptions.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = new SymmetricSecurityKey(
                    Encoding.UTF8.GetBytes(employeeOptions.Value.SigningKey)),
                ValidateIssuer = true,
                ValidIssuer = EmployeeTokenService.Issuer,
                ValidateAudience = true,
                ValidAudience = EmployeeTokenService.Audience,
                ValidateLifetime = true,
                RequireExpirationTime = true,
                ClockSkew = TimeSpan.FromSeconds(30),
                NameClaimType = JwtRegisteredClaimNames.Name,
                RoleClaimType = EmployeeTokenService.RoleClaim,
                LifetimeValidator = (notBefore, expires, _, validationParameters) =>
                {
                    var now = timeProvider.GetUtcNow();
                    var clockSkew = validationParameters.ClockSkew;
                    return (!validationParameters.RequireExpirationTime || expires.HasValue)
                        && (!notBefore.HasValue || notBefore.Value <= now.Add(clockSkew))
                        && (!expires.HasValue || expires.Value >= now.Subtract(clockSkew));
                }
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
    options.AddPolicy(EmployeeTokenService.StaffAuthorizationPolicy, policy =>
    {
        policy.AddAuthenticationSchemes(EmployeeTokenService.AuthenticationScheme);
        policy.RequireAuthenticatedUser();
        policy.RequireRole(EmployeeRoles.Waiter, EmployeeRoles.Manager);
    });
    options.AddPolicy(WaiterWorkflowService.AuthorizationPolicy, policy =>
    {
        policy.AddAuthenticationSchemes(EmployeeTokenService.AuthenticationScheme);
        policy.RequireAuthenticatedUser();
        policy.RequireRole(EmployeeRoles.Waiter);
    });
    options.AddPolicy(ManagerInterventionService.AuthorizationPolicy, policy =>
    {
        policy.AddAuthenticationSchemes(EmployeeTokenService.AuthenticationScheme);
        policy.RequireAuthenticatedUser();
        policy.RequireRole(EmployeeRoles.Manager);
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
    await DevelopmentDataSeeder.SeedAsync(
        dbContext,
        scope.ServiceProvider.GetRequiredService<UserManager<Employee>>(),
        scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>(),
        builder.Configuration,
        logger);
}

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapHub<StaffHub>("/hubs/staff");

app.Run();

public partial class Program
{
}
