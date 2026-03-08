using System.Security.Claims;
using System.Text;
using API.Extensions;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using MindIxDb.Api.Extensions;
using MindIxDb.Api.Middlewares;
using MindIxDb.Infrastructure.Observability;
using mindixdb.Infrastructure.DbContexts;
using OpenTelemetry.Exporter;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

var builder = WebApplication.CreateBuilder(args);
builder.Logging.ClearProviders();
builder.Logging.AddConsole();
builder.Logging.AddDebug();

if (builder.Environment.IsDevelopment())
{
    builder.Logging.AddFilter("OpenTelemetry", LogLevel.Debug);
    builder.Logging.AddFilter("OpenTelemetry.Exporter.OpenTelemetryProtocol", LogLevel.Debug);
}
var langfuseConfig = new ConfigurationBuilder()
    .SetBasePath(builder.Environment.ContentRootPath)
    .AddJsonFile("appsettings.json", optional: false, reloadOnChange: true)
    .AddJsonFile($"appsettings.{builder.Environment.EnvironmentName}.json", optional: true, reloadOnChange: true)
    .Build();

// Добавляем Swagger
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerWithJwtAuth();
builder.Services.AddApplicationServices();
builder.Services.AddHostedService<SubscriptionSchedulerWorker>();
builder.Services.AddHttpClient();
builder.Services.Configure<LangfuseOptions>(langfuseConfig.GetSection("Langfuse"));
builder.Services.AddSingleton<LangfuseTracing>();
if (builder.Environment.IsDevelopment())
{
    builder.Services.AddHostedService<LangfuseDiagnosticsHostedService>();
}
builder.Services.AddOpenTelemetry()
    .ConfigureResource(resource => resource.AddService("MindIxDb.Backend"))
    .WithTracing(tracing =>
    {
        // Явно указываем AlwaysOnSampler для гарантии создания Activities
        tracing.SetSampler(new AlwaysOnSampler());

        tracing
            .AddSource(LangfuseTracing.ActivitySourceName);

        var options = langfuseConfig.GetSection("Langfuse").Get<LangfuseOptions>() ?? new LangfuseOptions();
        if (options.Enabled && options.HasCredentials() && !string.IsNullOrWhiteSpace(options.Host))
        {
            var authValue = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{options.PublicKey}:{options.SecretKey}"));
            tracing.AddOtlpExporter(exporter =>
            {
                exporter.Protocol = OtlpExportProtocol.HttpProtobuf;
                exporter.Endpoint = new Uri($"{options.Host.TrimEnd('/')}/api/public/otel/v1/traces");
                exporter.Headers = $"Authorization=Basic {authValue}";
            });
        }
    });
builder.Services.AddCors(options =>
{
    options.AddPolicy("FrontendPolicy", policy =>
    {
        policy
            .WithOrigins(
                "http://localhost:4200",
                "https://app.mindixdb.com")
            .AllowAnyHeader()
            .AllowAnyMethod()
            .AllowCredentials();
    });
});
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = builder.Configuration["Jwt:Issuer"],
            ValidAudience = builder.Configuration["Jwt:Audience"],
            IssuerSigningKey = new SymmetricSecurityKey(
                Encoding.UTF8.GetBytes(builder.Configuration["Jwt:SecretKey"])),
            NameClaimType = ClaimTypes.NameIdentifier // 👈 вот это добавь
        };
        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = context =>
            {
                var accessToken = context.Request.Query["access_token"];
                var path = context.HttpContext.Request.Path;
                if (!string.IsNullOrEmpty(accessToken) && path.StartsWithSegments("/hubs/chat"))
                    context.Token = accessToken;
                return Task.CompletedTask;
            }
        };
    });

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("Default")));
builder.Services.Configure<ApiBehaviorOptions>(options => { options.SuppressModelStateInvalidFilter = true; });
builder.Services.AddControllers(options => { options.Filters.Add<ModelValidationFilter>(); });
builder.Services.AddSignalR();

var app = builder.Build();
await BotUserSeeder.EnsureBotUserExistsAsync(app.Services);
var optionsSnapshot = langfuseConfig.GetSection("Langfuse").Get<LangfuseOptions>() ?? new LangfuseOptions();
var hasCredentials = optionsSnapshot.HasCredentials();
var exporterEnabled = optionsSnapshot.Enabled && hasCredentials && !string.IsNullOrWhiteSpace(optionsSnapshot.Host);
var exporterReason = exporterEnabled
    ? "enabled"
    : optionsSnapshot.Enabled
        ? hasCredentials
            ? "disabled: missing host"
            : "disabled: missing keys"
        : "disabled: Langfuse.Enabled=false";
app.Logger.LogInformation(
    "Langfuse startup: Environment={Environment} Enabled={Enabled} Host={Host} HasCredentials={HasCredentials} Exporter={ExporterState}",
    app.Environment.EnvironmentName,
    optionsSnapshot.Enabled,
    optionsSnapshot.Host,
    hasCredentials,
    exporterReason);
app.UseMiddleware<ExceptionHandlingMiddleware>();
app.UseSwagger();
app.UseSwaggerUI(c =>
{
    c.SwaggerEndpoint("/swagger/v1/swagger.json", "My API v1");
    c.RoutePrefix = "";
});
app.UseStaticFiles();
app.UseCors("FrontendPolicy");
app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapHub<ChatHub>("/hubs/chat");
app.Run();
