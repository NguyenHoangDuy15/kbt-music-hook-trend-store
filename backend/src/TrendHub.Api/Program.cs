using Scalar.AspNetCore;
using TrendHub.Api.Endpoints;
using TrendHub.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

// Trong môi trường Development, ASP.NET tự đọc user-secrets theo UserSecretsId (trendhub-local).
builder.Services.AddTrendHubPersistence(builder.Configuration);
builder.Services.AddOpenApi();   // sinh tài liệu OpenAPI 3.1 từ chính code endpoint

var app = builder.Build();

app.MapOpenApi();                // GET /openapi/v1.json → frontend sinh type TypeScript từ đây
app.MapScalarApiReference(o => o.WithTitle("TrendHub API"));   // GET /scalar → giao diện thử API

app.MapHealthEndpoints();
app.MapCatalogEndpoints();

app.Run();
