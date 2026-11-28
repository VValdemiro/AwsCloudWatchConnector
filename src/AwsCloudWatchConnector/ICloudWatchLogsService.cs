using Amazon.CloudWatchLogs.Model;

namespace AwsCloudWatchConnector;

/// <summary>
/// Internal abstraction over AmazonCloudWatchLogsClient to enable unit testing.
/// </summary>
public interface ICloudWatchLogsService
{
    Task CreateLogGroupAsync(CreateLogGroupRequest request);
    Task CreateLogStreamAsync(CreateLogStreamRequest request);
    Task<PutLogEventsResponse> PutLogEventsAsync(PutLogEventsRequest request);
    Task<FilterLogEventsResponse> FilterLogEventsAsync(FilterLogEventsRequest request);
}
