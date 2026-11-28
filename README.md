# AwsCloudWatchConnector

An [OutSystems ODC External Logic](https://success.outsystems.com/documentation/outsystems_developer_cloud/building_apps/extend_your_apps_with_external_logic/) library that exposes five server actions for writing logs and metrics to Amazon CloudWatch and for querying alarms and log events.

---

## Table of Contents

- [How Credentials Work in ODC](#how-credentials-work-in-odc)
- [Actions Reference](#actions-reference)
- [Platform Limits](#platform-limits)
- [IAM Policy](#iam-policy)
- [Deployment](#deployment)

---

## How Credentials Work in ODC

This library is **shared at the organisation level** in ODC. Each application that consumes it must supply its own AWS credentials at call time — there is no shared secret stored inside the library.

The recommended pattern is to store the four credential fields as **ODC Settings** (Secrets) in each application and pass them to the `AwsCredentials` structure on every action call:

| ODC Setting Name           | Maps to `AwsCredentials` field |
|----------------------------|--------------------------------|
| `AWS_ACCESS_KEY_ID`        | `AccessKeyId`                  |
| `AWS_SECRET_ACCESS_KEY`    | `SecretAccessKey`              |
| `AWS_REGION`               | `Region`                       |
| `AWS_SESSION_TOKEN`        | `SessionToken` (optional)      |

> **Security note:** Credentials are never logged, never included in error messages, and never persisted by this library.

---

## Actions Reference

### 1. `WriteStructuredLog`

Writes a single structured log event to a CloudWatch Logs stream. Creates the log group and stream automatically if they do not exist.

**Input parameters:**

| Parameter       | Type             | Description                                   |
|-----------------|------------------|-----------------------------------------------|
| `credentials`   | `AwsCredentials` | AWS credentials for this call.                |
| `logGroupName`  | `Text`           | CloudWatch log group name.                    |
| `logStreamName` | `Text`           | CloudWatch log stream name.                   |
| `entry`         | `LogEntryItem`   | The log event (level, message, context JSON). |

**Output:** `LogWriteResult` — `IsSuccess`, `ErrorMessage`, `AcceptedCount`, `RejectedCount`.

**Limit enforced:** Rejects individual events exceeding **256 KB** (AWS per-event limit).

---

### 2. `WriteBatchLogs`

Writes a list of log events. Sorts them chronologically and auto-splits them into sub-batches of ≤ 1 MB / ≤ 10 000 events each. Rejects the entire call when the total serialised payload exceeds **4.5 MB** (ODC limit guard).

**Input parameters:**

| Parameter       | Type                   | Description                                     |
|-----------------|------------------------|-------------------------------------------------|
| `credentials`   | `AwsCredentials`       | AWS credentials for this call.                  |
| `logGroupName`  | `Text`                 | CloudWatch log group name.                      |
| `logStreamName` | `Text`                 | CloudWatch log stream name.                     |
| `entries`       | `List<LogEntryItem>`   | List of log events to write.                    |

**Output:** `LogWriteResult` — includes `AcceptedCount` (sum across all sub-batches) and `RejectedCount` (events individually exceeding 256 KB).

---

### 3. `PublishCustomMetric`

Publishes a single custom metric data point.

**Input parameters:**

| Parameter         | Type                    | Description                                                       |
|-------------------|-------------------------|-------------------------------------------------------------------|
| `credentials`     | `AwsCredentials`        | AWS credentials for this call.                                    |
| `metricNamespace` | `Text`                  | CloudWatch namespace (e.g. `MyApp/Performance`).                  |
| `metricName`      | `Text`                  | Metric name.                                                      |
| `value`           | `Decimal`               | Metric value.                                                     |
| `unit`            | `Text`                  | CloudWatch unit string. Falls back to `None` if unrecognised.     |
| `dimensions`      | `List<MetricDimension>` | Optional list of name/value dimension pairs.                      |

**Output:** `MetricPublishResult` — `IsSuccess`, `ErrorMessage`.

Valid `unit` values: `Seconds`, `Microseconds`, `Milliseconds`, `Bytes`, `Kilobytes`, `Megabytes`, `Gigabytes`, `Terabytes`, `Bits`, `Kilobits`, `Megabits`, `Gigabits`, `Terabits`, `Percent`, `Count`, `Bytes/Second`, `Kilobytes/Second`, `Megabytes/Second`, `Gigabytes/Second`, `Terabytes/Second`, `Bits/Second`, `Kilobits/Second`, `Megabits/Second`, `Gigabits/Second`, `Terabits/Second`, `Count/Second`, `None`.

---

### 4. `GetAlarmsByState`

Returns CloudWatch alarms filtered by state and optional name prefix.

**Input parameters:**

| Parameter        | Type             | Description                                                      |
|------------------|------------------|------------------------------------------------------------------|
| `credentials`    | `AwsCredentials` | AWS credentials for this call.                                   |
| `stateFilter`    | `Text`           | `OK`, `ALARM`, or `INSUFFICIENT_DATA`. Leave empty for all.      |
| `alarmNamePrefix`| `Text`           | Optional name prefix filter.                                     |
| `maxRecords`     | `Integer`        | Max results to return (default 20, capped at 100).               |

**Output:** `AlarmsQueryResult` — `IsSuccess`, `ErrorMessage`, `JsonOutput` (JSON array of `CloudWatchAlarmInfo`).

---

### 5. `QueryLogEvents`

Queries recent log events from a log group using a CloudWatch Logs filter pattern.

**Input parameters:**

| Parameter       | Type             | Description                                              |
|-----------------|------------------|----------------------------------------------------------|
| `credentials`   | `AwsCredentials` | AWS credentials for this call.                           |
| `logGroupName`  | `Text`           | Log group to query.                                      |
| `filterPattern` | `Text`           | CloudWatch filter pattern. Empty string returns all.     |
| `minutesBack`   | `Integer`        | How many minutes back to search (default 60).            |
| `limit`         | `Integer`        | Max events to return (default 50).                       |

**Output:** `LogsQueryResult` — `IsSuccess`, `ErrorMessage`, `JsonOutput` (JSON array of `QueriedLogEvent`).

---

## Platform Limits

| Limit                              | Value          | Enforced by                      |
|------------------------------------|----------------|----------------------------------|
| ODC action timeout                 | 95 s (hard)    | ODC runtime                      |
| AWS client timeout (configured)    | 70 s           | `AwsCloudWatchConnectorImpl`     |
| Max retries on AWS errors          | 2              | `AwsCloudWatchConnectorImpl`     |
| ODC payload limit (hard)           | 5.5 MB         | ODC runtime                      |
| ODC payload guard (WriteBatchLogs) | 4.5 MB         | `WriteBatchLogs` pre-check       |
| AWS per-event limit                | 256 KB         | `WriteStructuredLog`, `WriteBatchLogs` |
| AWS batch size                     | 1 MB           | `WriteBatchLogs` auto-chunking   |
| AWS batch event count              | 10 000 events  | `WriteBatchLogs` auto-chunking   |

---

## IAM Policy

The IAM user or role supplying credentials needs the following minimum permissions:

```json
{
  "Version": "2012-10-17",
  "Statement": [
    {
      "Sid": "CloudWatchLogsWrite",
      "Effect": "Allow",
      "Action": [
        "logs:CreateLogGroup",
        "logs:CreateLogStream",
        "logs:PutLogEvents",
        "logs:FilterLogEvents"
      ],
      "Resource": "arn:aws:logs:*:*:log-group:*"
    },
    {
      "Sid": "CloudWatchMetrics",
      "Effect": "Allow",
      "Action": [
        "cloudwatch:PutMetricData",
        "cloudwatch:DescribeAlarms"
      ],
      "Resource": "*"
    }
  ]
}
```

Scope the `logs:*` resource ARN to specific log groups if the principle of least privilege requires it.

---

## Deployment

Use `generate_upload_package.ps1` at the workspace root to build, test, and produce the upload ZIP:

```powershell
.\generate_upload_package.ps1
```

The script outputs `AwsCloudWatchConnector.zip` at the workspace root containing only the DLLs required by ODC. Upload this ZIP in the ODC Portal under **External Logic**.
