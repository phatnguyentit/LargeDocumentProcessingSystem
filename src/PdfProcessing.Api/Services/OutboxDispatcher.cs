using PdfProcessing.Core.Data;
using PdfProcessing.Core.Messaging;

namespace PdfProcessing.Api.Services;

/// <summary>
/// Relays committed outbox rows to the queue (docs/03 "Consistency note").
/// The /complete handler commits the status flip AND the outbox row together;
/// this loop is the only thing that puts jobs on SQS, so DB and queue never
/// diverge. SendAsync is at-least-once and the worker is idempotent, so a crash
/// between SendAsync and MarkDispatched merely causes a harmless re-send.
/// </summary>
public sealed class OutboxDispatcher(
    DocumentRepository repo, SqsJobQueue queue, ILogger<OutboxDispatcher> log)
    : BackgroundService
{
    private static readonly TimeSpan IdleDelay = TimeSpan.FromSeconds(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        log.LogInformation("Outbox dispatcher started");
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var batch = await repo.FetchUndispatchedAsync(20, stoppingToken);
                if (batch.Count == 0)
                {
                    await Task.Delay(IdleDelay, stoppingToken);
                    continue;
                }

                foreach (var (outboxId, job) in batch)
                {
                    await queue.SendAsync(job, stoppingToken);
                    await repo.MarkDispatchedAsync(outboxId, stoppingToken);
                    log.LogInformation("Dispatched job for {DocId}", job.DocId);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                log.LogError(ex, "Outbox dispatch failed; retrying");
                await Task.Delay(TimeSpan.FromSeconds(3), stoppingToken);
            }
        }
    }
}
