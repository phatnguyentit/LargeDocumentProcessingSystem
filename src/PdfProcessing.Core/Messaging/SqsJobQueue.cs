using System.Text.Json;
using Amazon.Runtime;
using Amazon.SQS;
using Amazon.SQS.Model;
using Microsoft.Extensions.Options;
using PdfProcessing.Core.Configuration;

namespace PdfProcessing.Core.Messaging;

/// <summary>A received job plus the handle needed to ack (delete) or extend it.</summary>
public sealed record ReceivedJob(ProcessingJob Job, string ReceiptHandle, int ReceiveCount);

/// <summary>SQS-backed job queue (LocalStack locally, real SQS in prod).</summary>
public sealed class SqsJobQueue
{
    private readonly AmazonSQSClient _sqs;
    private readonly string _queueName;
    private readonly string _dlqName;
    private string? _queueUrl;
    private string? _dlqUrl;

    public SqsJobQueue(IOptions<AwsOptions> options)
    {
        var o = options.Value;
        _queueName = o.QueueName;
        _dlqName = o.ResolvedDlqName;

        var config = new AmazonSQSConfig();
        if (!string.IsNullOrWhiteSpace(o.SqsServiceUrl))
        {
            config.ServiceURL = o.SqsServiceUrl;
            config.AuthenticationRegion = o.Region;
        }
        else
        {
            config.RegionEndpoint = Amazon.RegionEndpoint.GetBySystemName(o.Region);
        }

        // LocalStack: static throwaway creds. Real AWS: SDK default chain (IAM role).
        _sqs = o.SqsUsesCustomEndpoint
            ? new AmazonSQSClient(new BasicAWSCredentials(o.SqsAccessKey ?? "test", o.SqsSecretKey ?? "test"), config)
            : new AmazonSQSClient(config);
    }

    private async Task<string> QueueUrlAsync(CancellationToken ct)
        => _queueUrl ??= (await _sqs.GetQueueUrlAsync(_queueName, ct)).QueueUrl;

    private async Task<string> DlqUrlAsync(CancellationToken ct)
        => _dlqUrl ??= (await _sqs.GetQueueUrlAsync(_dlqName, ct)).QueueUrl;

    public async Task SendAsync(ProcessingJob job, CancellationToken ct = default)
    {
        var url = await QueueUrlAsync(ct);
        await _sqs.SendMessageAsync(new SendMessageRequest
        {
            QueueUrl = url,
            MessageBody = JsonSerializer.Serialize(job)
        }, ct);
    }

    /// <summary>Long-poll for one job. Returns null on an empty poll.</summary>
    public async Task<ReceivedJob?> ReceiveAsync(CancellationToken ct = default)
    {
        var url = await QueueUrlAsync(ct);
        return await ReceiveFromAsync(url, ct);
    }

    /// <summary>Long-poll the dead-letter queue (for the DLQ monitor).</summary>
    public async Task<ReceivedJob?> ReceiveFromDlqAsync(CancellationToken ct = default)
    {
        var url = await DlqUrlAsync(ct);
        return await ReceiveFromAsync(url, ct);
    }

    private async Task<ReceivedJob?> ReceiveFromAsync(string url, CancellationToken ct)
    {
        var resp = await _sqs.ReceiveMessageAsync(new ReceiveMessageRequest
        {
            QueueUrl = url,
            MaxNumberOfMessages = 1,
            WaitTimeSeconds = 20, // long poll
            MessageSystemAttributeNames = ["ApproximateReceiveCount"]
        }, ct);

        var msg = resp.Messages?.FirstOrDefault();
        if (msg is null) return null;

        var job = JsonSerializer.Deserialize<ProcessingJob>(msg.Body)!;
        var count = msg.Attributes is not null
            && msg.Attributes.TryGetValue("ApproximateReceiveCount", out var c)
            && int.TryParse(c, out var n) ? n : 1;
        return new ReceivedJob(job, msg.ReceiptHandle, count);
    }

    /// <summary>Ack: delete the message so it is not redelivered.</summary>
    public async Task AckAsync(string receiptHandle, CancellationToken ct = default)
    {
        var url = await QueueUrlAsync(ct);
        await _sqs.DeleteMessageAsync(url, receiptHandle, ct);
    }

    /// <summary>Ack a message on the DLQ (after recording the failure).</summary>
    public async Task AckDlqAsync(string receiptHandle, CancellationToken ct = default)
    {
        var url = await DlqUrlAsync(ct);
        await _sqs.DeleteMessageAsync(url, receiptHandle, ct);
    }

    /// <summary>Heartbeat-extend the visibility timeout for a long-running job.</summary>
    public async Task ExtendVisibilityAsync(string receiptHandle, int seconds, CancellationToken ct = default)
    {
        var url = await QueueUrlAsync(ct);
        await _sqs.ChangeMessageVisibilityAsync(url, receiptHandle, seconds, ct);
    }
}
