using Microsoft.Extensions.Options;
using PdfProcessing.Core.Data;
using PdfProcessing.Core.Messaging;

namespace PdfProcessing.Worker;

/// <summary>
/// Main worker loop (docs/04 "Worker lifecycle"). Long-polls the queue, guards
/// idempotency, tiles the PDF, marks the doc ready, then acks. On failure it does
/// NOT ack -- the message returns after the visibility timeout and retries, and
/// after maxReceiveCount SQS redrives it to the DLQ (handled by DlqMonitor).
/// </summary>
public sealed class TilingWorker(
    SqsJobQueue queue, DocumentRepository repo, TilingService tiling,
    IOptions<WorkerOptions> opt, ILogger<TilingWorker> log) : BackgroundService
{
    private readonly WorkerOptions _opt = opt.Value;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        log.LogInformation("Tiling worker started");
        while (!stoppingToken.IsCancellationRequested)
        {
            ReceivedJob? received;
            try
            {
                received = await queue.ReceiveAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                log.LogError(ex, "Queue receive failed; backing off");
                try { await Task.Delay(TimeSpan.FromSeconds(3), stoppingToken); }
                catch (OperationCanceledException) { break; }
                continue;
            }

            if (received is null) continue; // empty long-poll
            await HandleAsync(received, stoppingToken);
        }
    }

    private async Task HandleAsync(ReceivedJob received, CancellationToken ct)
    {
        var job = received.Job;
        try
        {
            // Idempotency guard: already ready -> ack and move on (no reprocessing).
            if (!await repo.TryBeginProcessingAsync(job.DocId, ct))
            {
                log.LogInformation("Doc {DocId} already ready; acking duplicate", job.DocId);
                await queue.AckAsync(received.ReceiptHandle, ct);
                return;
            }

            var pageCount = await tiling.ProcessAsync(job,
                heartbeat: () => queue.ExtendVisibilityAsync(
                    received.ReceiptHandle, _opt.VisibilityExtensionSeconds, ct),
                ct);

            await repo.SetReadyAsync(job.DocId, pageCount, ct);
            await queue.AckAsync(received.ReceiptHandle, ct);
            log.LogInformation("Doc {DocId} ready ({Pages} pages)", job.DocId, pageCount);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Shutting down: leave the message un-acked for redelivery.
        }
        catch (Exception ex)
        {
            // Do NOT ack: let SQS redeliver (attempt {Count}); DLQ catches the rest.
            log.LogError(ex, "Doc {DocId} processing failed (receive #{Count}); will retry",
                job.DocId, received.ReceiveCount);
        }
    }
}
