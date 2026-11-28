using System.Text;
using System.Text.Json;
using Amazon;
using Amazon.CloudWatch;
using Amazon.CloudWatch.Model;
using Amazon.CloudWatchLogs;
using Amazon.CloudWatchLogs.Model;
using Amazon.Runtime;
using Microsoft.Extensions.Logging;

namespace AwsCloudWatchConnector;

/// <summary>
/// OutSystems ODC External Logic implementation for Amazon CloudWatch.
/// </summary>
public class AwsCloudWatchConnectorImpl : IAwsCloudWatchConnector
{
    // ODC hard limit: 95 s. We use 70 s + 2 retries to stay well under it.
    private const int ClientTimeoutSeconds = 70;
    private const int MaxErrorRetry = 2;

    // AWS PutLogEvents limits
    internal const int AwsBatchMaxBytes = 1_048_576;   // 1 MB per batch
    internal const int AwsBatchMaxEvents = 10_000;      // 10 000 events per batch
    internal const int AwsEventOverheadBytes = 26;      // per-event overhead added by AWS
    internal const int AwsMaxEventBytes = 262_144;      // 256 KB per individual event

    // ODC payload limit guard: reject before even calling AWS
    internal const int OdcMaxPayloadBytes = 4_718_592;  // 4.5 MB

    private readonly ILogger<AwsCloudWatchConnectorImpl> _logger;

    // Factory functions — overrideable in tests
    internal Func<AwsCredentials, ICloudWatchLogsService>? LogsClientFactory { get; set; }
    internal Func<AwsCredentials, ICloudWatchMetricsService>? MetricsClientFactory { get; set; }

    public AwsCloudWatchConnectorImpl(ILogger<AwsCloudWatchConnectorImpl> logger)
    {
        _logger = logger;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // 1. WriteStructuredLog
    // ─────────────────────────────────────────────────────────────────────────

    public LogWriteResult WriteStructuredLog(
        AwsCredentials credentials,
        string logGroupName,
        string logStreamName,
        LogEntryItem entry)
    {
        try
        {
            var serialised = SerialiseEntry(entry);
            var eventBytes = Encoding.UTF8.GetByteCount(serialised) + AwsEventOverheadBytes;

            if (eventBytes > AwsMaxEventBytes)
            {
                return new LogWriteResult
                {
                    IsSuccess = false,
                    ErrorMessage = $"Log event exceeds the 256 KB per-event limit imposed by Amazon CloudWatch " +
                                   $"(event size: {eventBytes:N0} bytes). Reduce the Message or ContextJson payload.",
                    AcceptedCount = 0,
                    RejectedCount = 1
                };
            }

            var ts = ParseTimestamp(entry.TimestampUtc);
            var inputEvent = new InputLogEvent
            {
                Timestamp = ts,
                Message = serialised
            };

            var client = GetLogsClient(credentials);

            EnsureLogGroupAndStream(client, logGroupName, logStreamName).GetAwaiter().GetResult();

            var request = new PutLogEventsRequest
            {
                LogGroupName = logGroupName,
                LogStreamName = logStreamName,
                LogEvents = [inputEvent]
            };

            client.PutLogEventsAsync(request).GetAwaiter().GetResult();

            _logger.LogInformation("WriteStructuredLog succeeded for group={LogGroup} stream={LogStream}",
                logGroupName, logStreamName);

            return new LogWriteResult { IsSuccess = true, AcceptedCount = 1, RejectedCount = 0 };
        }
        catch (Exception ex)
        {
            var safe = SanitiseException(ex);
            _logger.LogError("WriteStructuredLog failed: {Error}", safe);
            return new LogWriteResult { IsSuccess = false, ErrorMessage = safe };
        }
    }

    // ─────────────────────────────────────────────────────────────────────────
    // 2. WriteBatchLogs
    // ─────────────────────────────────────────────────────────────────────────

    public LogWriteResult WriteBatchLogs(
        AwsCredentials credentials,
        string logGroupName,
        string logStreamName,
        List<LogEntryItem> entries)
    {
        try
        {
            if (entries == null || entries.Count == 0)
                return new LogWriteResult { IsSuccess = true, AcceptedCount = 0, RejectedCount = 0 };

            // ── ODC payload guard ────────────────────────────────────────────
            var totalRawBytes = entries.Sum(e =>
                Encoding.UTF8.GetByteCount(SerialiseEntry(e)) + AwsEventOverheadBytes);

            if (totalRawBytes > OdcMaxPayloadBytes)
            {
                return new LogWriteResult
                {
                    IsSuccess = false,
                    ErrorMessage = $"Total batch payload ({totalRawBytes:N0} bytes) exceeds the 4.5 MB ODC limit " +
                                   $"(hard platform limit is 5.5 MB). Split the batch into smaller chunks before calling WriteBatchLogs.",
                    AcceptedCount = 0,
                    RejectedCount = entries.Count
                };
            }

            // ── Build validated event list, rejecting oversized individual events ──
            int rejected = 0;
            var validEvents = new List<(DateTime Ts, InputLogEvent Ev, int Bytes)>(entries.Count);

            foreach (var entry in entries)
            {
                var serialised = SerialiseEntry(entry);
                var bytes = Encoding.UTF8.GetByteCount(serialised) + AwsEventOverheadBytes;
                if (bytes > AwsMaxEventBytes)
                {
                    _logger.LogWarning("WriteBatchLogs: rejecting oversized event ({Bytes} bytes > 256 KB limit).", bytes);
                    rejected++;
                    continue;
                }
                validEvents.Add((ParseTimestamp(entry.TimestampUtc), new InputLogEvent
                {
                    Timestamp = ParseTimestamp(entry.TimestampUtc),
                    Message = serialised
                }, bytes));
            }

            // ── Sort chronologically (required by AWS) ───────────────────────
            validEvents.Sort((a, b) => a.Ts.CompareTo(b.Ts));

            // ── Auto-chunk into sub-batches ──────────────────────────────────
            var chunks = ChunkEvents(validEvents);
            _logger.LogInformation("WriteBatchLogs: {ValidCount} valid events split into {Chunks} sub-batch(es).",
                validEvents.Count, chunks.Count);

            var client = GetLogsClient(credentials);
            EnsureLogGroupAndStream(client, logGroupName, logStreamName).GetAwaiter().GetResult();

            int accepted = 0;
            foreach (var chunk in chunks)
            {
                var request = new PutLogEventsRequest
                {
                    LogGroupName = logGroupName,
                    LogStreamName = logStreamName,
                    LogEvents = chunk.Select(c => c.Ev).ToList()
                };

                client.PutLogEventsAsync(request).GetAwaiter().GetResult();
                accepted += chunk.Count;
                _logger.LogInformation("WriteBatchLogs: sub-batch of {Count} events sent.", chunk.Count);
            }

            return new LogWriteResult { IsSuccess = true, AcceptedCount = accepted, RejectedCount = rejected };
        }
        catch (Exception ex)
        {
            var safe = SanitiseException(ex);
            _logger.LogError("WriteBatchLogs failed: {Error}", safe);
            return new LogWriteResult { IsSuccess = false, ErrorMessage = safe };
        }
    }

    // ─────────────────────────────────────────────────────────────────────────
    // 3. PublishCustomMetric
    // ─────────────────────────────────────────────────────────────────────────

    public MetricPublishResult PublishCustomMetric(
        AwsCredentials credentials,
        string metricNamespace,
        string metricName,
        double value,
        string unit,
        List<MetricDimension> dimensions)
    {
        try
        {
            var standardUnit = ParseStandardUnit(unit); // returns Amazon.CloudWatch.StandardUnit

            var dims = (dimensions ?? [])
                .Where(d => !string.IsNullOrWhiteSpace(d.Name))
                .Select(d => new Dimension { Name = d.Name, Value = d.Value })
                .ToList();

            var datum = new MetricDatum
            {
                MetricName = metricName,
                Value = value,
                Unit = standardUnit,
                TimestampUtc = DateTime.UtcNow,
                Dimensions = dims
            };

            var request = new PutMetricDataRequest
            {
                Namespace = metricNamespace,
                MetricData = [datum]
            };

            var client = GetMetricsClient(credentials);
            client.PutMetricDataAsync(request).GetAwaiter().GetResult();

            _logger.LogInformation("PublishCustomMetric succeeded: namespace={Namespace} metric={Metric} value={Value} unit={Unit}",
                metricNamespace, metricName, value, standardUnit);

            return new MetricPublishResult { IsSuccess = true };
        }
        catch (Exception ex)
        {
            var safe = SanitiseException(ex);
            _logger.LogError("PublishCustomMetric failed: {Error}", safe);
            return new MetricPublishResult { IsSuccess = false, ErrorMessage = safe };
        }
    }

    // ─────────────────────────────────────────────────────────────────────────
    // 4. GetAlarmsByState
    // ─────────────────────────────────────────────────────────────────────────

    public AlarmsQueryResult GetAlarmsByState(
        AwsCredentials credentials,
        string stateFilter,
        string alarmNamePrefix,
        int maxRecords)
    {
        try
        {
            if (maxRecords <= 0) maxRecords = 20;
            if (maxRecords > 100) maxRecords = 100;

            var request = new DescribeAlarmsRequest
            {
                MaxRecords = maxRecords
            };

            if (!string.IsNullOrWhiteSpace(stateFilter))
            {
                // StateValue is an AWS ConstantClass, not a .NET enum
                var sv = Amazon.CloudWatch.StateValue.FindValue(stateFilter.ToUpperInvariant());
                if (sv != null)
                    request.StateValue = sv;
            }

            if (!string.IsNullOrWhiteSpace(alarmNamePrefix))
                request.AlarmNamePrefix = alarmNamePrefix;

            var client = GetMetricsClient(credentials);
            var response = client.DescribeAlarmsAsync(request).GetAwaiter().GetResult();

            var alarms = response.MetricAlarms.Select(a => new CloudWatchAlarmInfo
            {
                AlarmName = a.AlarmName,
                StateValue = a.StateValue?.Value ?? string.Empty,
                StateReason = a.StateReason ?? string.Empty,
                UpdatedTimestamp = a.StateUpdatedTimestamp.ToString("o"),
                AlarmArn = a.AlarmArn ?? string.Empty
            }).ToList();

            var json = JsonSerializer.Serialize(alarms);
            _logger.LogInformation("GetAlarmsByState returned {Count} alarm(s).", alarms.Count);

            return new AlarmsQueryResult { IsSuccess = true, JsonOutput = json };
        }
        catch (Exception ex)
        {
            var safe = SanitiseException(ex);
            _logger.LogError("GetAlarmsByState failed: {Error}", safe);
            return new AlarmsQueryResult { IsSuccess = false, ErrorMessage = safe };
        }
    }

    // ─────────────────────────────────────────────────────────────────────────
    // 5. QueryLogEvents
    // ─────────────────────────────────────────────────────────────────────────

    public LogsQueryResult QueryLogEvents(
        AwsCredentials credentials,
        string logGroupName,
        string filterPattern,
        int minutesBack,
        int limit)
    {
        try
        {
            if (minutesBack <= 0) minutesBack = 60;
            if (limit <= 0) limit = 50;

            var endTime = DateTime.UtcNow;
            var startTime = endTime.AddMinutes(-minutesBack);

            var request = new FilterLogEventsRequest
            {
                LogGroupName = logGroupName,
                FilterPattern = filterPattern ?? string.Empty,
                StartTime = new DateTimeOffset(startTime).ToUnixTimeMilliseconds(),
                EndTime = new DateTimeOffset(endTime).ToUnixTimeMilliseconds(),
                Limit = limit
            };

            var client = GetLogsClient(credentials);
            var response = client.FilterLogEventsAsync(request).GetAwaiter().GetResult();

            var events = response.Events.Select(e => new QueriedLogEvent
            {
                TimestampUtc = DateTimeOffset.FromUnixTimeMilliseconds(e.Timestamp).UtcDateTime.ToString("o"),
                Message = e.Message ?? string.Empty,
                LogStreamName = e.LogStreamName ?? string.Empty
            }).ToList();

            var json = JsonSerializer.Serialize(events);
            _logger.LogInformation("QueryLogEvents returned {Count} event(s) from group={LogGroup}.", events.Count, logGroupName);

            return new LogsQueryResult { IsSuccess = true, JsonOutput = json };
        }
        catch (Exception ex)
        {
            var safe = SanitiseException(ex);
            _logger.LogError("QueryLogEvents failed: {Error}", safe);
            return new LogsQueryResult { IsSuccess = false, ErrorMessage = safe };
        }
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Internal helpers
    // ─────────────────────────────────────────────────────────────────────────

    internal static string SerialiseEntry(LogEntryItem entry)
    {
        var parts = new StringBuilder();
        var level = string.IsNullOrWhiteSpace(entry.Level) ? "INFO" : entry.Level.ToUpperInvariant();
        parts.Append($"[{level}] {entry.Message}");
        if (!string.IsNullOrWhiteSpace(entry.ContextJson))
            parts.Append($" | context={entry.ContextJson}");
        return parts.ToString();
    }

    internal static DateTime ParseTimestamp(string? iso8601)
    {
        if (!string.IsNullOrWhiteSpace(iso8601) &&
            DateTime.TryParse(iso8601, null, System.Globalization.DateTimeStyles.RoundtripKind, out var dt))
        {
            return dt.ToUniversalTime();
        }
        return DateTime.UtcNow;
    }

    internal static List<List<(DateTime Ts, InputLogEvent Ev, int Bytes)>> ChunkEvents(
        List<(DateTime Ts, InputLogEvent Ev, int Bytes)> events)
    {
        var chunks = new List<List<(DateTime, InputLogEvent, int)>>();
        var current = new List<(DateTime, InputLogEvent, int)>();
        int currentBytes = 0;

        foreach (var ev in events)
        {
            bool wouldExceedBytes = currentBytes + ev.Bytes > AwsBatchMaxBytes;
            bool wouldExceedCount = current.Count >= AwsBatchMaxEvents;

            if (current.Count > 0 && (wouldExceedBytes || wouldExceedCount))
            {
                chunks.Add(current);
                current = [];
                currentBytes = 0;
            }

            current.Add(ev);
            currentBytes += ev.Bytes;
        }

        if (current.Count > 0)
            chunks.Add(current);

        return chunks;
    }

    private static async Task EnsureLogGroupAndStream(
        ICloudWatchLogsService client,
        string logGroupName,
        string logStreamName)
    {
        try
        {
            await client.CreateLogGroupAsync(new CreateLogGroupRequest { LogGroupName = logGroupName });
        }
        catch (ResourceAlreadyExistsException) { /* already there — expected */ }

        try
        {
            await client.CreateLogStreamAsync(new CreateLogStreamRequest
            {
                LogGroupName = logGroupName,
                LogStreamName = logStreamName
            });
        }
        catch (ResourceAlreadyExistsException) { /* already there — expected */ }
    }

    private ICloudWatchLogsService GetLogsClient(AwsCredentials creds)
    {
        if (LogsClientFactory != null)
            return LogsClientFactory(creds);

        return new DefaultCloudWatchLogsService(BuildLogsClient(creds));
    }

    private ICloudWatchMetricsService GetMetricsClient(AwsCredentials creds)
    {
        if (MetricsClientFactory != null)
            return MetricsClientFactory(creds);

        return new DefaultCloudWatchMetricsService(BuildMetricsClient(creds));
    }

    private static AmazonCloudWatchLogsClient BuildLogsClient(AwsCredentials creds)
    {
        var config = new AmazonCloudWatchLogsConfig
        {
            RegionEndpoint = ParseRegion(creds.Region),
            Timeout = TimeSpan.FromSeconds(ClientTimeoutSeconds),
            MaxErrorRetry = MaxErrorRetry
        };
        return new AmazonCloudWatchLogsClient(BuildAwsCredentials(creds), config);
    }

    private static AmazonCloudWatchClient BuildMetricsClient(AwsCredentials creds)
    {
        var config = new AmazonCloudWatchConfig
        {
            RegionEndpoint = ParseRegion(creds.Region),
            Timeout = TimeSpan.FromSeconds(ClientTimeoutSeconds),
            MaxErrorRetry = MaxErrorRetry
        };
        return new AmazonCloudWatchClient(BuildAwsCredentials(creds), config);
    }

    private static AWSCredentials BuildAwsCredentials(AwsCredentials creds)
    {
        if (!string.IsNullOrWhiteSpace(creds.SessionToken))
            return new SessionAWSCredentials(creds.AccessKeyId, creds.SecretAccessKey, creds.SessionToken);

        return new BasicAWSCredentials(creds.AccessKeyId, creds.SecretAccessKey);
    }

    private static RegionEndpoint ParseRegion(string region)
    {
        if (string.IsNullOrWhiteSpace(region))
            return RegionEndpoint.EUWest1;

        return RegionEndpoint.GetBySystemName(region);
    }

    private static readonly HashSet<string> KnownStandardUnits = new(StringComparer.OrdinalIgnoreCase)
    {
        "Seconds", "Microseconds", "Milliseconds",
        "Bytes", "Kilobytes", "Megabytes", "Gigabytes", "Terabytes",
        "Bits", "Kilobits", "Megabits", "Gigabits", "Terabits",
        "Percent", "Count",
        "Bytes/Second", "Kilobytes/Second", "Megabytes/Second", "Gigabytes/Second", "Terabytes/Second",
        "Bits/Second", "Kilobits/Second", "Megabits/Second", "Gigabits/Second", "Terabits/Second",
        "Count/Second", "None"
    };

    private static Amazon.CloudWatch.StandardUnit ParseStandardUnit(string? unit)
    {
        if (!string.IsNullOrWhiteSpace(unit) && KnownStandardUnits.Contains(unit))
        {
            return Amazon.CloudWatch.StandardUnit.FindValue(unit);
        }
        return Amazon.CloudWatch.StandardUnit.None;
    }

    /// <summary>
    /// Returns a sanitised error message that never contains credential values.
    /// </summary>
    internal static string SanitiseException(Exception ex)
    {
        // Deliberately exclude the full stack trace to avoid leaking credentials
        // that might appear in inner exception messages from some AWS SDK versions.
        return ex switch
        {
            AmazonServiceException ase =>
                $"AWS error {ase.ErrorCode} (HTTP {(int)ase.StatusCode}): {ase.Message}",
            AmazonClientException ace =>
                $"AWS client error: {ace.Message}",
            _ =>
                $"Unexpected error ({ex.GetType().Name}): {ex.Message}"
        };
    }
}
