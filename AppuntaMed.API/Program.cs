using AppuntaMed.API.Health;
using AppuntaMed.API.Jobs;
using AppuntaMed.API.Middleware;
using AppuntaMed.API.Observability;
using AppuntaMed.API.Utilities;
using AppuntaMed.Application;
using AppuntaMed.Notifications;
using AppuntaMed.Persistence;
using AppuntaMed.Security;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.

builder.Services.AddControllers();

builder.Services.AddHttpClient();

builder.Services.AddApplicationServices();
builder.Services.AddPersistenceServices(seedDemoData: builder.Configuration.GetValue<bool>("Seeding:DemoData")); //Demo data is opt-in
builder.Services.AddNotificationServices();
builder.Services.AddSecurityServices();

builder.Services.AddExceptionHandler<ExceptionHandler>();
builder.Services.AddProblemDetails();

builder.Services.AddHostedService<AppointmentReminderJob>();
builder.Services.AddHostedService<OutboxProcessorJob>();

builder.Services.AddOpenApi();
builder.Services.AddSingleton<AppMetrics>();
builder.Services.AddScoped<OutboxPoller>();
builder.AddAppTelemetry();
builder.Services.AddHealthChecks()
   .AddCheck<OutboxHealthCheck>("outbox", tags: [OutboxHealthCheck.Tag]);

// --- CONFIGURACIÓN DE KEYCLOAK / JWT BEARER ---
var authority = builder.Configuration["Authentication:Authority"];
var requireHttps = builder.Configuration.GetValue<bool>("Authentication:RequireHttpsMetadata");
var audience = builder.Configuration["Authentication:Audience"];


builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
	.AddJwtBearer(options =>
	{
		options.MapInboundClaims = false;
		options.Authority = authority;
		options.Audience = audience;
		options.RequireHttpsMetadata = requireHttps;

		options.TokenValidationParameters = new TokenValidationParameters
		{
			ValidateIssuer = true,
			ValidateAudience = true,
			ValidateLifetime = true,
			ValidateIssuerSigningKey = true,
			NameClaimType = KeycloakClaims.Username,
			RoleClaimType = KeycloakClaims.Roles
		};		
	});

builder.Services.AddAuthorization();

builder.Services.AddHttpContextAccessor();

builder.Services.AddAppAuthorization();


var app = builder.Build();

if (app.Configuration.GetValue<bool>("Database:MigrateOnStartup"))
{
	await using var scope = app.Services.CreateAsyncScope();
	var dbContext = scope.ServiceProvider.GetRequiredService<AppuntaMedDbContext>();
	await dbContext.Database.MigrateAsync();
}

// Configure the HTTP request pipeline.

if (app.Environment.IsDevelopment())
{
	app.MapOpenApi();
	app.MapScalarApiReference(options =>
	{
		options.WithTitle("AppuntaMed API").WithTheme(ScalarTheme.BluePlanet);			
	});
}

app.UseExceptionHandler();

app.UseHttpsRedirection();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

// /health: is the API up (what Docker and the smoke test use). /health/outbox: are the emails getting out.
app.MapHealthChecks("/health", new HealthCheckOptions { Predicate = check => !check.Tags.Contains(OutboxHealthCheck.Tag) });
app.MapHealthChecks("/health/outbox", new HealthCheckOptions { Predicate = check => check.Tags.Contains(OutboxHealthCheck.Tag) });

app.Run();

public partial class Program { }  //Program class visible to WebApplicationFactory<Program> in the tests.