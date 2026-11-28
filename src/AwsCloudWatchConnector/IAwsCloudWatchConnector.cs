using OutSystems.ExternalLibraries.SDK;

namespace AwsCloudWatchConnector;

/// <summary>
/// OutSystems ODC External Logic interface for Amazon CloudWatch.
/// All credentials are passed per-call by the consuming ODC application.
/// </summary>
[OSInterface(
    Name = "AwsCloudWatchConnector",
    Description = "Provides actions to write logs and metrics to Amazon CloudWatch and to query alarms and log events.",
    IconResourceName = "AwsCloudWatchConnector.resources.icon.png")]
public interface IAwsCloudWatchConnector
{
    /// <summary>
    /// Writes a single structured log event to a CloudWatch Logs stream.
    /// Creates the log group and stream automatically when they do not exist.
    /// </summary>
    [OSAction(
        Description = "Writes a single structured log event to CloudWatch Logs. Creates the log group and stream if they do not exist.",
        ReturnName = "Result",
        ReturnDescription = "Outcome of the write operation.")]
    LogWriteResult WriteStructuredLog(
        [OSParameter(Description = "AWS credentials for this call.")] AwsCredentials credentials,
        [OSParameter(Description = "Name of the CloudWatch log group.")] string logGroupName,
        [OSParameter(Description = "Name of the CloudWatch log stream.")] string logStreamName,
        [OSParameter(Description = "Log entry to write.")] LogEntryItem entry);

    /// <summary>
    /// Writes a batch of structured log events.
    /// Events are sorted chronologically and split into sub-batches of ≤1 MB / ≤10 000 events.
    /// Rejects the entire call when the total serialised payload exceeds 4.5 MB.
    /// </summary>
    [OSAction(
        Description = "Writes a batch of structured log events to CloudWatch Logs. Auto-chunks large batches. Rejects payloads over 4.5 MB.",
        ReturnName = "Result",
        ReturnDescription = "Outcome of the batch write operation including accepted and rejected counts.")]
    LogWriteResult WriteBatchLogs(
        [OSParameter(Description = "AWS credentials for this call.")] AwsCredentials credentials,
        [OSParameter(Description = "Name of the CloudWatch log group.")] string logGroupName,
        [OSParameter(Description = "Name of the CloudWatch log stream.")] string logStreamName,
        [OSParameter(Description = "List of log entries to write.")] List<LogEntryItem> entries);

    /// <summary>
    /// Publishes a single custom metric data point to CloudWatch Metrics.
    /// </summary>
    [OSAction(
        Description = "Publishes a single custom metric data point to CloudWatch Metrics.",
        ReturnName = "Result",
        ReturnDescription = "Outcome of the metric publish operation.")]
    MetricPublishResult PublishCustomMetric(
        [OSParameter(Description = "AWS credentials for this call.")] AwsCredentials credentials,
        [OSParameter(Description = "CloudWatch metric namespace.")] string metricNamespace,
        [OSParameter(Description = "Metric name.")] string metricName,
        [OSParameter(Description = "Metric value.")] double value,
        [OSParameter(Description = "CloudWatch StandardUnit string (e.g. Count, Bytes, Milliseconds). Falls back to None when unrecognised.")] string unit,
        [OSParameter(Description = "List of metric dimensions.")] List<MetricDimension> dimensions);

    /// <summary>
    /// Retrieves CloudWatch alarms filtered by state and optional name prefix.
    /// </summary>
    [OSAction(
        Description = "Returns CloudWatch alarms matching the given state filter and optional name prefix.",
        ReturnName = "Result",
        ReturnDescription = "Query result with a JSON array of alarm objects.")]
    AlarmsQueryResult GetAlarmsByState(
        [OSParameter(Description = "AWS credentials for this call.")] AwsCredentials credentials,
        [OSParameter(Description = "State filter: OK, ALARM or INSUFFICIENT_DATA.")] string stateFilter,
        [OSParameter(Description = "Optional prefix to filter alarm names.")] string alarmNamePrefix,
        [OSParameter(Description = "Maximum number of alarms to return (default 20, max 100).")] int maxRecords);

    /// <summary>
    /// Queries recent log events from a log group using a CloudWatch filter pattern.
    /// </summary>
    [OSAction(
        Description = "Queries recent log events from a CloudWatch log group using a filter pattern.",
        ReturnName = "Result",
        ReturnDescription = "Query result with a JSON array of log events.")]
    LogsQueryResult QueryLogEvents(
        [OSParameter(Description = "AWS credentials for this call.")] AwsCredentials credentials,
        [OSParameter(Description = "Name of the CloudWatch log group to query.")] string logGroupName,
        [OSParameter(Description = "CloudWatch filter pattern (empty string returns all events).")] string filterPattern,
        [OSParameter(Description = "How many minutes back to search (default 60).")] int minutesBack,
        [OSParameter(Description = "Maximum number of events to return (default 50).")] int limit);
}
