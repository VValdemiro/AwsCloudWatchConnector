using Amazon.CloudWatchLogs;
using Amazon.CloudWatchLogs.Model;

namespace AwsCloudWatchConnector;

/// <summary>
/// Production implementation of ICloudWatchLogsService that wraps the real AWS SDK client.
/// </summary>
internal sealed class DefaultCloudWatchLogsService : ICloudWatchLogsService, IDisposable
{
    private readonly AmazonCloudWatchLogsClient _client;

    public DefaultCloudWatchLogsService(AmazonCloudWatchLogsClient client)
    {
        _client = client;
    }

    public Task CreateLogGroupAsync(CreateLogGroupRequest request) =>
        _client.CreateLogGroupAsync(request);

    public Task CreateLogStreamAsync(CreateLogStreamRequest request) =>
        _client.CreateLogStreamAsync(request);

    public Task<PutLogEventsResponse> PutLogEventsAsync(PutLogEventsRequest request) =>
        _client.PutLogEventsAsync(request);

    public Task<FilterLogEventsResponse> FilterLogEventsAsync(FilterLogEventsRequest request) =>
        _client.FilterLogEventsAsync(request);

    public void Dispose() => _client.Dispose();
}
