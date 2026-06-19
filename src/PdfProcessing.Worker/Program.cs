using PdfProcessing.Core;
using PdfProcessing.Worker;

var builder = Host.CreateApplicationBuilder(args);

// Shared infra: Postgres, S3, SQS.
builder.Services.AddPdfProcessingCore(builder.Configuration);

builder.Services.Configure<WorkerOptions>(builder.Configuration.GetSection(WorkerOptions.SectionName));
builder.Services.AddSingleton<TilingService>();

builder.Services.AddHostedService<TilingWorker>();  // queue -> tiles -> ready
builder.Services.AddHostedService<DlqMonitor>();    // DLQ -> failed

var host = builder.Build();
host.Run();
