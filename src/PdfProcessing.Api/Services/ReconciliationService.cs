using PdfProcessing.Core.Data;

namespace PdfProcessing.Api.Services;

/// <summary>
/// Periodic sweep that re-enqueues documents stuck in 'queued'/'processing' past
/// a threshold (docs/03 "reconcile orphaned queued rows"; docs/08 failure mode
/// "API crash between DB write and enqueue"). The worker is idempotent, so
/// re-enqueuing is always safe.
/// </summary>
public sealed class ReconciliationService(
    DocumentRepository repo, ILogger<ReconciliationService> log) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan StuckThreshold = TimeSpan.FromMinutes(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Stagger the first run so startup isn't noisy.
        try { await Task.Delay(Interval, stoppingToken); } catch (OperationCanceledException) { return; }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var requeued = await repo.ReconcileStuckAsync(StuckThreshold, stoppingToken);
                if (requeued > 0) log.LogWarning("Reconciliation re-enqueued {Count} stuck document(s)", requeued);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { log.LogError(ex, "Reconciliation sweep failed"); }

            try { await Task.Delay(Interval, stoppingToken); } catch (OperationCanceledException) { break; }
        }
    }
}
