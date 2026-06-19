using PdfProcessing.Core.Data;
using PdfProcessing.Core.Messaging;

namespace PdfProcessing.Worker;

/// <summary>
/// Drains the dead-letter queue and records the terminal failure (docs/08 failure
/// mode "Corrupt / unreadable PDF -> retries exhausted -> DLQ -> status = failed").
/// A message reaches the DLQ only after the main queue's maxReceiveCount retries.
/// </summary>
public sealed class DlqMonitor(
    SqsJobQueue queue, DocumentRepository repo, ILogger<DlqMonitor> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        log.LogInformation("DLQ monitor started");
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var dead = await queue.ReceiveFromDlqAsync(stoppingToken);
                if (dead is null) continue;

                await repo.SetFailedAsync(dead.Job.DocId,
                    "Processing failed after retries; moved to DLQ", stoppingToken);
                await queue.AckDlqAsync(dead.ReceiptHandle, stoppingToken);
                log.LogWarning("Doc {DocId} marked failed (DLQ)", dead.Job.DocId);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                log.LogError(ex, "DLQ monitor error; backing off");
                try { await Task.Delay(TimeSpan.FromSeconds(3), stoppingToken); }
                catch (OperationCanceledException) { break; }
            }
        }
    }
}
