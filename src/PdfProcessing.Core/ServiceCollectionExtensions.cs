using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PdfProcessing.Core.Configuration;
using PdfProcessing.Core.Data;
using PdfProcessing.Core.Messaging;
using PdfProcessing.Core.Storage;

namespace PdfProcessing.Core;

public static class ServiceCollectionExtensions
{
    /// <summary>Registers shared infrastructure (DB, S3, SQS) for API and Worker.</summary>
    public static IServiceCollection AddPdfProcessingCore(this IServiceCollection services,
        IConfiguration config)
    {
        services.Configure<AwsOptions>(config.GetSection(AwsOptions.SectionName));

        var connString = config.GetConnectionString("Postgres")
            ?? throw new InvalidOperationException("ConnectionStrings:Postgres is required");

        services.AddSingleton(new Db(connString));
        services.AddSingleton<DocumentRepository>();
        services.AddSingleton<S3Storage>();
        services.AddSingleton<SqsJobQueue>();

        return services;
    }
}
