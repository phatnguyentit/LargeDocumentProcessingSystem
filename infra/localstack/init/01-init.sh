#!/bin/bash
# LocalStack "ready" hook — SQS ONLY. Object storage (S3) now lives in MinIO
# (see infra/minio/init.sh); LocalStack here just provides the queue + DLQ
# (docs/02). Runs automatically when LocalStack reports ready
# (mounted into /etc/localstack/init/ready.d/).
set -euo pipefail

AWS="awslocal"

echo "[init] creating SQS queue + DLQ..."

# --- Queue + DLQ (docs/02 SQS + DLQ) --------------------------------------
DLQ_URL=$($AWS sqs create-queue --queue-name pdf-processing-dlq \
  --query QueueUrl --output text)
DLQ_ARN=$($AWS sqs get-queue-attributes --queue-url "$DLQ_URL" \
  --attribute-names QueueArn --query 'Attributes.QueueArn' --output text)

# Main queue redrives to the DLQ after 5 receives.
# VisibilityTimeout is short (60s) for LOCAL testing so failed jobs retry quickly
# and reach the DLQ in a few minutes. In production use a long timeout (e.g. 900s)
# for big files; the worker also heartbeat-extends visibility while processing.
$AWS sqs create-queue --queue-name pdf-processing \
  --attributes "{
    \"VisibilityTimeout\":\"60\",
    \"ReceiveMessageWaitTimeSeconds\":\"20\",
    \"RedrivePolicy\":\"{\\\"deadLetterTargetArn\\\":\\\"$DLQ_ARN\\\",\\\"maxReceiveCount\\\":\\\"5\\\"}\"
  }" >/dev/null

echo "[init] done. queues=[pdf-processing, pdf-processing-dlq]"
