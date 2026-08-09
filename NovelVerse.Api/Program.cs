using NovelVerse.Application;
using NovelVerse.Infrastructure;
using NovelVerse.Api.Extensions;
using NovelVerse.Api.Health;
using NovelVerse.Api.OpenApi;
using NovelVerse.Api.Observability;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.

builder.Services.AddApiFoundation(builder.Configuration, builder.Environment);
builder.Services.AddDeploymentObservability(builder.Configuration);
builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration, builder.Environment.IsDevelopment());
builder.Services.AddDeploymentHealthChecks();
// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi(options =>
{
    options.AddDocumentTransformer(JwtBearerOpenApiTransformers.AddSecuritySchemeAsync);
    options.AddOperationTransformer(JwtBearerOpenApiTransformers.AddSecurityRequirementAsync);
});

var app = builder.Build();

app.UseExceptionHandler();

if (!app.Environment.IsDevelopment())
    app.UseForwardedHeaders();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapScalarApiReference(options => options
        .AddPreferredSecuritySchemes([JwtBearerOpenApiTransformers.SchemeId])
        .EnablePersistentAuthentication());
}

// Local Browser E2E and the documented Development HTTP profile intentionally
// run on plain localhost. Production retains HTTPS redirection.
if (!app.Environment.IsDevelopment())
{
    app.UseWhen(
        context => !string.Equals(context.Request.Path.Value, "/api/v1/health/live", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(context.Request.Path.Value, "/api/v1/health/ready", StringComparison.OrdinalIgnoreCase),
        branch => branch.UseHttpsRedirection());
}

app.UseCors(NovelVerse.Api.Configuration.CorsOptions.LocalFrontendPolicy);

app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/api/v1/notifications", StringComparison.Ordinal))
        context.Response.Headers.CacheControl = "private, no-store";
    else if (context.Request.Path.Value?.Contains("/comments", StringComparison.Ordinal) == true)
        context.Response.Headers.CacheControl = "no-store";
    await next(context);
});

app.UseAuthentication();
app.UseRateLimiter();
app.UseRequestTimeouts();
app.UseAuthorization();

app.MapControllers();
app.MapDeploymentHealthChecks();

app.Run();

public partial class Program;
