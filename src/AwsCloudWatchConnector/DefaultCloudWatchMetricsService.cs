using Amazon.CloudWatch;
using Amazon.CloudWatch.Model;

namespace AwsCloudWatchConnector;

/// <summary>
/// Production implementation of ICloudWatchMetricsService that wraps the real AWS SDK client.
/// </summary>
internal sealed class DefaultCloudWatchMetricsService : ICloudWatchMetricsService, IDisposable
{
    private readonly AmazonCloudWatchClient _client;

    public DefaultCloudWatchMetricsService(AmazonCloudWatchClient client)
    {
        _client = client;
    }

    public Task PutMetricDataAsync(PutMetricDataRequest request) =>
        _client.PutMetricDataAsync(request);

    public Task<DescribeAlarmsResponse> DescribeAlarmsAsync(DescribeAlarmsRequest request) =>
        _client.DescribeAlarmsAsync(request);

    public void Dispose() => _client.Dispose();
}
