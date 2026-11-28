using Amazon.CloudWatch.Model;

namespace AwsCloudWatchConnector;

/// <summary>
/// Internal abstraction over AmazonCloudWatchClient to enable unit testing.
/// </summary>
public interface ICloudWatchMetricsService
{
    Task PutMetricDataAsync(PutMetricDataRequest request);
    Task<DescribeAlarmsResponse> DescribeAlarmsAsync(DescribeAlarmsRequest request);
}
