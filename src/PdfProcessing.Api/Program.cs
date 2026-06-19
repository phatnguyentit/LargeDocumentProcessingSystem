using PdfProcessing.Api.Endpoints;
using PdfProcessing.Api.Services;
using PdfProcessing.Core;

var builder = WebApplication.CreateBuilder(args);

// Shared infra: Postgres, S3, SQS (docs/02-architecture.md).
builder.Services.AddPdfProcessingCore(builder.Configuration);

// Outbox dispatcher + reconciliation keep DB and queue consistent (docs/03).
builder.Services.AddHostedService<OutboxDispatcher>();
builder.Services.AddHostedService<ReconciliationService>();

// CORS so the React viewer/uploader (dev server) can call the API.
const string CorsPolicy = "spa";
builder.Services.AddCors(o => o.AddPolicy(CorsPolicy, p =>
    p.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod()));

var app = builder.Build();
app.UseCors(CorsPolicy);

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
app.MapUploadEndpoints();      // write path  (docs/03)
app.MapDocumentEndpoints();    // read path   (docs/05)

app.Run();
