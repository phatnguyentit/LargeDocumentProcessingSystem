namespace PdfProcessing.Core.Messaging;

/// <summary>Job payload placed on the queue (and in the outbox) for the worker.</summary>
public sealed record ProcessingJob(Guid DocId, string Bucket, string Key);
