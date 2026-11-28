using OutSystems.ExternalLibraries.SDK;

namespace AwsCloudWatchConnector;

/// <summary>AWS credentials passed by the consuming ODC application.</summary>
[OSStructure(Description = "AWS credentials used to authenticate CloudWatch API calls.")]
public struct AwsCredentials
{
    [OSStructureField(Description = "AWS Access Key ID.", IsMandatory = true)]
    public string AccessKeyId { get; set; }

    [OSStructureField(Description = "AWS Secret Access Key.", IsMandatory = true)]
    public string SecretAccessKey { get; set; }

    [OSStructureField(Description = "AWS Region (e.g. eu-west-1).", IsMandatory = true)]
    public string Region { get; set; }

    [OSStructureField(Description = "Optional STS session token for temporary credentials.", IsMandatory = false)]
    public string SessionToken { get; set; }
}

/// <summary>A single log entry sent to CloudWatch Logs.</summary>
[OSStructure(Description = "Represents one structured log event.")]
public struct LogEntryItem
{
    [OSStructureField(Description = "ISO-8601 UTC timestamp (e.g. 2026-11-28T10:00:00Z). Defaults to UtcNow when empty.", IsMandatory = false)]
    public string TimestampUtc { get; set; }

    [OSStructureField(Description = "Severity level: INFO, WARN, ERROR or AUDIT.", IsMandatory = false)]
    public string Level { get; set; }

    [OSStructureField(Description = "Human-readable log message.", IsMandatory = true)]
    public string Message { get; set; }

    [OSStructureField(Description = "Optional JSON string with additional context fields.", IsMandatory = false)]
    public string ContextJson { get; set; }
}

/// <summary>A CloudWatch metric dimension.</summary>
[OSStructure(Description = "Name/value pair that identifies a CloudWatch metric dimension.")]
public struct MetricDimension
{
    [OSStructureField(Description = "Dimension name.", IsMandatory = true)]
    public string Name { get; set; }

    [OSStructureField(Description = "Dimension value.", IsMandatory = true)]
    public string Value { get; set; }
}

/// <summary>Result of a single or batch log write operation.</summary>
[OSStructure(Description = "Result returned by WriteStructuredLog and WriteBatchLogs.")]
public struct LogWriteResult
{
    [OSStructureField(Description = "True when the operation succeeded.")]
    public bool IsSuccess { get; set; }

    [OSStructureField(Description = "Human-readable error message when IsSuccess is false.")]
    public string ErrorMessage { get; set; }

    [OSStructureField(Description = "Number of log events accepted by CloudWatch.")]
    public int AcceptedCount { get; set; }

    [OSStructureField(Description = "Number of log events rejected (e.g. exceeded 256 KB per-event limit).")]
    public int RejectedCount { get; set; }
}

/// <summary>Result of a custom metric publish operation.</summary>
[OSStructure(Description = "Result returned by PublishCustomMetric.")]
public struct MetricPublishResult
{
    [OSStructureField(Description = "True when the metric was published successfully.")]
    public bool IsSuccess { get; set; }

    [OSStructureField(Description = "Human-readable error message when IsSuccess is false.")]
    public string ErrorMessage { get; set; }
}

/// <summary>Alarm information returned from CloudWatch.</summary>
[OSStructure(Description = "Information about a single CloudWatch alarm.")]
public struct CloudWatchAlarmInfo
{
    [OSStructureField(Description = "Alarm name.")]
    public string AlarmName { get; set; }

    [OSStructureField(Description = "Current state: OK, ALARM or INSUFFICIENT_DATA.")]
    public string StateValue { get; set; }

    [OSStructureField(Description = "Human-readable reason for the current state.")]
    public string StateReason { get; set; }

    [OSStructureField(Description = "ISO-8601 UTC timestamp of the last state change.")]
    public string UpdatedTimestamp { get; set; }

    [OSStructureField(Description = "ARN of the alarm.")]
    public string AlarmArn { get; set; }
}

/// <summary>Result of a GetAlarmsByState query.</summary>
[OSStructure(Description = "Result returned by GetAlarmsByState.")]
public struct AlarmsQueryResult
{
    [OSStructureField(Description = "True when the query succeeded.")]
    public bool IsSuccess { get; set; }

    [OSStructureField(Description = "Human-readable error message when IsSuccess is false.")]
    public string ErrorMessage { get; set; }

    [OSStructureField(Description = "JSON array of CloudWatchAlarmInfo objects.")]
    public string JsonOutput { get; set; }
}

/// <summary>A single log event returned from a CloudWatch Logs filter query.</summary>
[OSStructure(Description = "A log event returned by QueryLogEvents.")]
public struct QueriedLogEvent
{
    [OSStructureField(Description = "ISO-8601 UTC timestamp of the event.")]
    public string TimestampUtc { get; set; }

    [OSStructureField(Description = "Log message text.")]
    public string Message { get; set; }

    [OSStructureField(Description = "Name of the log stream that produced this event.")]
    public string LogStreamName { get; set; }
}

/// <summary>Result of a QueryLogEvents operation.</summary>
[OSStructure(Description = "Result returned by QueryLogEvents.")]
public struct LogsQueryResult
{
    [OSStructureField(Description = "True when the query succeeded.")]
    public bool IsSuccess { get; set; }

    [OSStructureField(Description = "Human-readable error message when IsSuccess is false.")]
    public string ErrorMessage { get; set; }

    [OSStructureField(Description = "JSON array of QueriedLogEvent objects.")]
    public string JsonOutput { get; set; }
}
