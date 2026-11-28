using System.Text;
using Amazon.CloudWatchLogs.Model;
using AwsCloudWatchConnector;
using Xunit;

namespace AwsCloudWatchConnector.Tests;

/// <summary>
/// Unit tests for internal helpers that require no network access.
/// </summary>
public class HelperTests
{
    // ── SerialiseEntry ───────────────────────────────────────────────────────

    [Fact]
    public void SerialiseEntry_WithContextJson_IncludesBoth()
    {
        var entry = new LogEntryItem { Level = "WARN", Message = "hello", ContextJson = "{\"k\":1}" };
        var result = AwsCloudWatchConnectorImpl.SerialiseEntry(entry);
        Assert.Contains("[WARN]", result);
        Assert.Contains("hello", result);
        Assert.Contains("context=", result);
    }

    [Fact]
    public void SerialiseEntry_WithoutContextJson_OmitsContextSection()
    {
        var entry = new LogEntryItem { Level = "INFO", Message = "msg" };
        var result = AwsCloudWatchConnectorImpl.SerialiseEntry(entry);
        Assert.DoesNotContain("context=", result);
    }

    [Fact]
    public void SerialiseEntry_EmptyLevel_DefaultsToInfo()
    {
        var entry = new LogEntryItem { Message = "test" };
        var result = AwsCloudWatchConnectorImpl.SerialiseEntry(entry);
        Assert.Contains("[INFO]", result);
    }

    // ── ParseTimestamp ───────────────────────────────────────────────────────

    [Fact]
    public void ParseTimestamp_ValidIso8601_ReturnsUtc()
    {
        var ts = AwsCloudWatchConnectorImpl.ParseTimestamp("2026-11-28T10:00:00Z");
        Assert.Equal(DateTimeKind.Utc, ts.Kind);
        Assert.Equal(new DateTime(2026, 11, 28, 10, 0, 0, DateTimeKind.Utc), ts);
    }

    [Fact]
    public void ParseTimestamp_NullOrEmpty_ReturnsNowUtc()
    {
        var before = DateTime.UtcNow.AddSeconds(-1);
        var ts = AwsCloudWatchConnectorImpl.ParseTimestamp(null);
        Assert.True(ts >= before && ts <= DateTime.UtcNow.AddSeconds(1));
    }

    // ── SanitiseException ────────────────────────────────────────────────────

    [Fact]
    public void SanitiseException_GenericException_ReturnsTypeName()
    {
        var ex = new System.InvalidOperationException("something went wrong");
        var msg = AwsCloudWatchConnectorImpl.SanitiseException(ex);
        Assert.Contains("InvalidOperationException", msg);
        Assert.Contains("something went wrong", msg);
    }

    // ── ChunkEvents ──────────────────────────────────────────────────────────

    [Fact]
    public void ChunkEvents_EmptyList_ReturnsEmpty()
    {
        var result = AwsCloudWatchConnectorImpl.ChunkEvents([]);
        Assert.Empty(result);
    }

    [Fact]
    public void ChunkEvents_SmallBatch_SingleChunk()
    {
        var events = BuildEventList(5, 100); // 5 events × 100 bytes each
        var chunks = AwsCloudWatchConnectorImpl.ChunkEvents(events);
        Assert.Single(chunks);
        Assert.Equal(5, chunks[0].Count);
    }

    [Fact]
    public void ChunkEvents_ExceedsEventCount_SplitsCorrectly()
    {
        // Build 10 001 tiny events → must split into 2 chunks
        var events = BuildEventList(10_001, 10);
        var chunks = AwsCloudWatchConnectorImpl.ChunkEvents(events);
        Assert.Equal(2, chunks.Count);
        Assert.Equal(10_000, chunks[0].Count);
        Assert.Single(chunks[1]);
    }

    [Fact]
    public void ChunkEvents_Near1MBLimit_SplitsIntoCorrectNumberOfChunks()
    {
        // Each event: ~36 500 bytes content + 26 overhead = ~36 526 bytes.
        // 1 MB = 1 048 576 bytes → ~28 events fit per chunk.
        // 3 × 28 = 84 events totalling ~3.07 MB → should produce 3 chunks.
        int eventContentBytes = 36_500;
        int eventTotalBytes = eventContentBytes + 26;
        int eventsPerChunk = 1_048_576 / eventTotalBytes; // 28
        int totalEvents = eventsPerChunk * 3; // 84

        var events = BuildEventList(totalEvents, eventContentBytes);
        var chunks = AwsCloudWatchConnectorImpl.ChunkEvents(events);

        // Verify we got 3 chunks
        Assert.Equal(3, chunks.Count);

        // Verify total event count is preserved
        Assert.Equal(totalEvents, chunks.Sum(c => c.Count));

        // Verify each chunk respects both limits
        foreach (var chunk in chunks)
        {
            Assert.True(chunk.Count <= 10_000);
            var chunkBytes = chunk.Sum(e => e.Bytes);
            Assert.True(chunkBytes <= 1_048_576,
                $"Chunk byte size {chunkBytes} exceeds 1 MB limit.");
        }
    }

    [Fact]
    public void ChunkEvents_AutoChunking_AcceptedCountMatchesTotalValidEvents()
    {
        // 2.2 MB worth of events: each ~100 KB → 22 events → ~2 chunks at 1 MB each
        // 1 MB / (100_000 + 26) = 10 events per chunk → 3 chunks for 22 events
        int eventContentBytes = 100_000;
        int totalEvents = 22;

        var events = BuildEventList(totalEvents, eventContentBytes);
        var chunks = AwsCloudWatchConnectorImpl.ChunkEvents(events);

        int acceptedCount = chunks.Sum(c => c.Count);
        Assert.Equal(totalEvents, acceptedCount);

        // Ensure no single chunk exceeds 1 MB
        foreach (var chunk in chunks)
        {
            var chunkBytes = chunk.Sum(e => e.Bytes);
            Assert.True(chunkBytes <= 1_048_576);
        }
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    private static List<(DateTime Ts, InputLogEvent Ev, int Bytes)> BuildEventList(
        int count, int contentBytes)
    {
        var message = new string('x', contentBytes);
        var list = new List<(DateTime, InputLogEvent, int)>(count);
        var baseTs = DateTime.UtcNow;
        for (int i = 0; i < count; i++)
        {
            list.Add((baseTs.AddMilliseconds(i),
                new InputLogEvent { Timestamp = baseTs.AddMilliseconds(i), Message = message },
                contentBytes + 26));
        }
        return list;
    }
}
