using System.Text;
using Amazon.CloudWatch.Model;
using Amazon.CloudWatchLogs.Model;
using AwsCloudWatchConnector;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace AwsCloudWatchConnector.Tests;

/// <summary>
/// Mocked integration tests for AwsCloudWatchConnectorImpl.
/// These tests inject fakes for ICloudWatchLogsService and ICloudWatchMetricsService
/// so no real AWS connection is required.
/// </summary>
public class ConnectorMockedTests
{
    // These are the canonical AWS documentation placeholder values — not real credentials.
    // Source: https://docs.aws.amazon.com/IAM/latest/UserGuide/reference_policies_examples.html
    private static readonly AwsCredentials TestCreds = new()
    {
        AccessKeyId = "AKIAIOSFODNN7EXAMPLE",        // pragma: allowlist secret
        SecretAccessKey = "wJalrXUtnFEMI/K7MDENG/bPxRfiCYEXAMPLEKEY", // pragma: allowlist secret
        Region = "eu-west-1"
    };

    private static AwsCloudWatchConnectorImpl BuildConnector(
        Mock<ICloudWatchLogsService>? logsMock = null,
        Mock<ICloudWatchMetricsService>? metricsMock = null)
    {
        var connector = new AwsCloudWatchConnectorImpl(NullLogger<AwsCloudWatchConnectorImpl>.Instance);

        if (logsMock != null)
            connector.LogsClientFactory = _ => logsMock.Object;

        if (metricsMock != null)
            connector.MetricsClientFactory = _ => metricsMock.Object;

        return connector;
    }

    /// <summary>Configures a logs mock to silently accept CreateLogGroup/CreateLogStream calls.</summary>
    private static void SetupGroupAndStream(Mock<ICloudWatchLogsService> mock)
    {
        mock.Setup(m => m.CreateLogGroupAsync(It.IsAny<CreateLogGroupRequest>()))
            .Returns(Task.CompletedTask);
        mock.Setup(m => m.CreateLogStreamAsync(It.IsAny<CreateLogStreamRequest>()))
            .Returns(Task.CompletedTask);
    }

    // ── WriteStructuredLog ───────────────────────────────────────────────────

    [Fact]
    public void WriteStructuredLog_Success_ReturnsIsSuccessTrue()
    {
        var mock = new Mock<ICloudWatchLogsService>();
        SetupGroupAndStream(mock);
        mock.Setup(m => m.PutLogEventsAsync(It.IsAny<PutLogEventsRequest>()))
            .ReturnsAsync(new PutLogEventsResponse());

        var connector = BuildConnector(logsMock: mock);
        var result = connector.WriteStructuredLog(TestCreds, "my-group", "my-stream",
            new LogEntryItem { Level = "INFO", Message = "hello" });

        Assert.True(result.IsSuccess);
        Assert.Equal(1, result.AcceptedCount);
        Assert.Equal(0, result.RejectedCount);
        mock.Verify(m => m.PutLogEventsAsync(It.IsAny<PutLogEventsRequest>()), Times.Once);
    }

    [Fact]
    public void WriteStructuredLog_OversizedEvent_RejectsWithoutCallingAws()
    {
        var mock = new Mock<ICloudWatchLogsService>();
        var connector = BuildConnector(logsMock: mock);

        // Build a message that serialises to > 256 KB
        var bigMessage = new string('X', 300_000);
        var result = connector.WriteStructuredLog(TestCreds, "g", "s",
            new LogEntryItem { Level = "INFO", Message = bigMessage });

        Assert.False(result.IsSuccess);
        Assert.Contains("256 KB", result.ErrorMessage);
        Assert.Equal(0, result.AcceptedCount);
        Assert.Equal(1, result.RejectedCount);

        // PutLogEventsAsync must NOT have been called
        mock.Verify(m => m.PutLogEventsAsync(It.IsAny<PutLogEventsRequest>()), Times.Never);
    }

    [Fact]
    public void WriteStructuredLog_AwsException_ReturnsErrorWithoutCredentials()
    {
        var mock = new Mock<ICloudWatchLogsService>();
        mock.Setup(m => m.CreateLogGroupAsync(It.IsAny<CreateLogGroupRequest>()))
            .ThrowsAsync(new System.Net.Http.HttpRequestException("connection refused"));

        var connector = BuildConnector(logsMock: mock);
        var result = connector.WriteStructuredLog(TestCreds, "g", "s",
            new LogEntryItem { Level = "INFO", Message = "test" });

        Assert.False(result.IsSuccess);
        // Error message must not expose secret key or access key
        Assert.DoesNotContain(TestCreds.SecretAccessKey, result.ErrorMessage);
        Assert.DoesNotContain(TestCreds.AccessKeyId, result.ErrorMessage);
    }

    [Fact]
    public void WriteStructuredLog_LogGroupAlreadyExists_Succeeds()
    {
        var mock = new Mock<ICloudWatchLogsService>();
        mock.Setup(m => m.CreateLogGroupAsync(It.IsAny<CreateLogGroupRequest>()))
            .ThrowsAsync(new ResourceAlreadyExistsException("already exists"));
        mock.Setup(m => m.CreateLogStreamAsync(It.IsAny<CreateLogStreamRequest>()))
            .ThrowsAsync(new ResourceAlreadyExistsException("already exists"));
        mock.Setup(m => m.PutLogEventsAsync(It.IsAny<PutLogEventsRequest>()))
            .ReturnsAsync(new PutLogEventsResponse());

        var connector = BuildConnector(logsMock: mock);
        var result = connector.WriteStructuredLog(TestCreds, "g", "s",
            new LogEntryItem { Level = "INFO", Message = "idempotent" });

        Assert.True(result.IsSuccess);
    }

    // ── WriteBatchLogs ───────────────────────────────────────────────────────

    [Fact]
    public void WriteBatchLogs_SmallBatch_SinglePutLogEventsCall()
    {
        var mock = new Mock<ICloudWatchLogsService>();
        SetupGroupAndStream(mock);
        mock.Setup(m => m.PutLogEventsAsync(It.IsAny<PutLogEventsRequest>()))
            .ReturnsAsync(new PutLogEventsResponse());

        var connector = BuildConnector(logsMock: mock);
        var entries = Enumerable.Range(0, 10)
            .Select(i => new LogEntryItem { Level = "INFO", Message = $"msg {i}" })
            .ToList();

        var result = connector.WriteBatchLogs(TestCreds, "g", "s", entries);

        Assert.True(result.IsSuccess);
        Assert.Equal(10, result.AcceptedCount);
        Assert.Equal(0, result.RejectedCount);
        mock.Verify(m => m.PutLogEventsAsync(It.IsAny<PutLogEventsRequest>()), Times.Once);
    }

    [Fact]
    public void WriteBatchLogs_ExceedsOdcPayloadLimit_RejectsWithoutCallingAws()
    {
        var mock = new Mock<ICloudWatchLogsService>();
        var connector = BuildConnector(logsMock: mock);

        // Build entries totalling > 4.5 MB: 10 entries × ~500 KB each = ~5 MB
        var bigMessage = new string('Y', 500_000);
        var entries = Enumerable.Range(0, 10)
            .Select(_ => new LogEntryItem { Level = "INFO", Message = bigMessage })
            .ToList();

        var result = connector.WriteBatchLogs(TestCreds, "g", "s", entries);

        Assert.False(result.IsSuccess);
        Assert.Contains("4.5 MB", result.ErrorMessage);
        mock.Verify(m => m.PutLogEventsAsync(It.IsAny<PutLogEventsRequest>()), Times.Never);
    }

    [Fact]
    public void WriteBatchLogs_OversizedIndividualEvents_AreRejected()
    {
        var mock = new Mock<ICloudWatchLogsService>();
        SetupGroupAndStream(mock);
        mock.Setup(m => m.PutLogEventsAsync(It.IsAny<PutLogEventsRequest>()))
            .ReturnsAsync(new PutLogEventsResponse());

        var connector = BuildConnector(logsMock: mock);

        var entries = new List<LogEntryItem>
        {
            new() { Level = "INFO", Message = "small ok" },
            new() { Level = "ERROR", Message = new string('Z', 300_000) }, // > 256 KB
            new() { Level = "WARN",  Message = "another ok" }
        };

        var result = connector.WriteBatchLogs(TestCreds, "g", "s", entries);

        Assert.True(result.IsSuccess);
        Assert.Equal(2, result.AcceptedCount);
        Assert.Equal(1, result.RejectedCount);
    }

    [Fact]
    public void WriteBatchLogs_AutoChunking_Near1MB_SplitsIntoThreePutLogEventsCalls()
    {
        // Each event: 36 500 bytes of content + 26 overhead = 36 526 bytes.
        // 1 MB / 36 526 ≈ 28 events per chunk.
        // 28 × 3 = 84 events → 3 PutLogEvents calls expected.
        int eventContentBytes = 36_500;
        int eventTotalBytes = eventContentBytes + 26;
        int eventsPerChunk = AwsCloudWatchConnectorImpl.AwsBatchMaxBytes / eventTotalBytes; // 28
        int totalEvents = eventsPerChunk * 3; // 84

        var callCount = 0;
        int capturedAccepted = 0;

        var mock = new Mock<ICloudWatchLogsService>();
        SetupGroupAndStream(mock);
        mock.Setup(m => m.PutLogEventsAsync(It.IsAny<PutLogEventsRequest>()))
            .ReturnsAsync((PutLogEventsRequest req) =>
            {
                callCount++;
                capturedAccepted += req.LogEvents.Count;
                return new PutLogEventsResponse();
            });

        var connector = BuildConnector(logsMock: mock);
        var message = new string('A', eventContentBytes);
        var baseTs = DateTime.UtcNow;
        var entries = Enumerable.Range(0, totalEvents)
            .Select(i => new LogEntryItem
            {
                Level = "INFO",
                Message = message,
                TimestampUtc = baseTs.AddMilliseconds(i).ToString("o")
            })
            .ToList();

        var result = connector.WriteBatchLogs(TestCreds, "g", "s", entries);

        Assert.True(result.IsSuccess, result.ErrorMessage);
        Assert.Equal(3, callCount); // exactly 3 sub-batches
        Assert.Equal(totalEvents, result.AcceptedCount);
        Assert.Equal(0, result.RejectedCount);
        Assert.Equal(totalEvents, capturedAccepted);
    }

    [Fact]
    public void WriteBatchLogs_EmptyList_ReturnsSuccessWithZeroCounts()
    {
        var connector = BuildConnector();
        var result = connector.WriteBatchLogs(TestCreds, "g", "s", []);

        Assert.True(result.IsSuccess);
        Assert.Equal(0, result.AcceptedCount);
    }

    // ── PublishCustomMetric ──────────────────────────────────────────────────

    [Fact]
    public void PublishCustomMetric_Success_ReturnsIsSuccessTrue()
    {
        var mock = new Mock<ICloudWatchMetricsService>();
        mock.Setup(m => m.PutMetricDataAsync(It.IsAny<PutMetricDataRequest>()))
            .Returns(Task.CompletedTask);

        var connector = BuildConnector(metricsMock: mock);
        var dims = new List<MetricDimension> { new() { Name = "Service", Value = "API" } };
        var result = connector.PublishCustomMetric(TestCreds, "MyApp/Perf", "Latency", 123.4, "Milliseconds", dims);

        Assert.True(result.IsSuccess);
        mock.Verify(m => m.PutMetricDataAsync(It.Is<PutMetricDataRequest>(r =>
            r.Namespace == "MyApp/Perf" &&
            r.MetricData[0].MetricName == "Latency" &&
            r.MetricData[0].Value == 123.4)), Times.Once);
    }

    [Fact]
    public void PublishCustomMetric_UnknownUnit_FallsBackToNone()
    {
        PutMetricDataRequest? captured = null;
        var mock = new Mock<ICloudWatchMetricsService>();
        mock.Setup(m => m.PutMetricDataAsync(It.IsAny<PutMetricDataRequest>()))
            .Callback<PutMetricDataRequest>(r => captured = r)
            .Returns(Task.CompletedTask);

        var connector = BuildConnector(metricsMock: mock);
        connector.PublishCustomMetric(TestCreds, "ns", "metric", 1.0, "InvalidUnit", []);

        Assert.NotNull(captured);
        Assert.Equal(Amazon.CloudWatch.StandardUnit.None, captured!.MetricData[0].Unit);
    }

    [Fact]
    public void PublishCustomMetric_AwsException_ReturnsErrorWithoutCredentials()
    {
        var mock = new Mock<ICloudWatchMetricsService>();
        mock.Setup(m => m.PutMetricDataAsync(It.IsAny<PutMetricDataRequest>()))
            .ThrowsAsync(new System.Net.Http.HttpRequestException("connection refused"));

        var connector = BuildConnector(metricsMock: mock);
        var result = connector.PublishCustomMetric(TestCreds, "ns", "m", 1.0, "Count", []);

        Assert.False(result.IsSuccess);
        Assert.DoesNotContain(TestCreds.SecretAccessKey, result.ErrorMessage);
        Assert.DoesNotContain(TestCreds.AccessKeyId, result.ErrorMessage);
    }

    // ── GetAlarmsByState ─────────────────────────────────────────────────────

    [Fact]
    public void GetAlarmsByState_ReturnsJsonWithAlarms()
    {
        var mock = new Mock<ICloudWatchMetricsService>();
        mock.Setup(m => m.DescribeAlarmsAsync(It.IsAny<DescribeAlarmsRequest>()))
            .ReturnsAsync(new DescribeAlarmsResponse
            {
                MetricAlarms =
                [
                    new MetricAlarm
                    {
                        AlarmName = "HighCpuAlarm",
                        StateValue = Amazon.CloudWatch.StateValue.ALARM,
                        StateReason = "threshold exceeded",
                        StateUpdatedTimestamp = new DateTime(2026, 11, 28, 12, 0, 0, DateTimeKind.Utc),
                        AlarmArn = "arn:aws:cloudwatch:eu-west-1:123:alarm:HighCpuAlarm"
                    }
                ]
            });

        var connector = BuildConnector(metricsMock: mock);
        var result = connector.GetAlarmsByState(TestCreds, "ALARM", "", 20);

        Assert.True(result.IsSuccess);
        Assert.Contains("HighCpuAlarm", result.JsonOutput);
        Assert.Contains("threshold exceeded", result.JsonOutput);
    }

    [Fact]
    public void GetAlarmsByState_MaxRecordsZero_DefaultsTo20()
    {
        DescribeAlarmsRequest? captured = null;
        var mock = new Mock<ICloudWatchMetricsService>();
        mock.Setup(m => m.DescribeAlarmsAsync(It.IsAny<DescribeAlarmsRequest>()))
            .Callback<DescribeAlarmsRequest>(r => captured = r)
            .ReturnsAsync(new DescribeAlarmsResponse { MetricAlarms = [] });

        var connector = BuildConnector(metricsMock: mock);
        connector.GetAlarmsByState(TestCreds, "", "", 0);

        Assert.Equal(20, captured!.MaxRecords);
    }

    // ── QueryLogEvents ───────────────────────────────────────────────────────

    [Fact]
    public void QueryLogEvents_ReturnsJsonWithEvents()
    {
        var mock = new Mock<ICloudWatchLogsService>();
        mock.Setup(m => m.FilterLogEventsAsync(It.IsAny<FilterLogEventsRequest>()))
            .ReturnsAsync(new FilterLogEventsResponse
            {
                Events =
                [
                    new FilteredLogEvent
                    {
                        Timestamp = new DateTimeOffset(2026, 11, 28, 10, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds(),
                        Message = "[INFO] Application started",
                        LogStreamName = "app-stream"
                    }
                ]
            });

        var connector = BuildConnector(logsMock: mock);
        var result = connector.QueryLogEvents(TestCreds, "my-group", "", 60, 50);

        Assert.True(result.IsSuccess);
        Assert.Contains("Application started", result.JsonOutput);
        Assert.Contains("app-stream", result.JsonOutput);
    }

    [Fact]
    public void QueryLogEvents_AwsException_ReturnsErrorWithoutCredentials()
    {
        var mock = new Mock<ICloudWatchLogsService>();
        mock.Setup(m => m.FilterLogEventsAsync(It.IsAny<FilterLogEventsRequest>()))
            .ThrowsAsync(new System.Net.Http.HttpRequestException("timeout"));

        var connector = BuildConnector(logsMock: mock);
        var result = connector.QueryLogEvents(TestCreds, "g", "", 60, 50);

        Assert.False(result.IsSuccess);
        Assert.DoesNotContain(TestCreds.SecretAccessKey, result.ErrorMessage);
        Assert.DoesNotContain(TestCreds.AccessKeyId, result.ErrorMessage);
    }
}
