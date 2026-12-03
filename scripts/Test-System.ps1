param(
    [string]$BaseUrl = "http://localhost:8080",
    [int]$TimeoutSeconds = 60,
    [int]$MinimumWorkers = 0
)

$ErrorActionPreference = "Stop"
$BaseUrl = $BaseUrl.TrimEnd("/")

if ($MinimumWorkers -gt 0) {
    $workerIds = @(docker compose ps --status running --quiet notification-worker)
    if ($LASTEXITCODE -ne 0) {
        throw "Could not query running notification-worker containers."
    }
    if ($workerIds.Count -lt $MinimumWorkers) {
        throw "Expected at least $MinimumWorkers running notification workers; found $($workerIds.Count)."
    }
}

function Wait-ForCampaign {
    param(
        [string]$CampaignId,
        [scriptblock]$Condition,
        [int]$Timeout
    )

    $deadline = [DateTime]::UtcNow.AddSeconds($Timeout)
    do {
        $campaign = Invoke-RestMethod -Uri "$BaseUrl/campaigns/$CampaignId"
        if (& $Condition $campaign) {
            return $campaign
        }

        Start-Sleep -Seconds 1
    } while ([DateTime]::UtcNow -lt $deadline)

    throw "Timed out waiting for campaign $CampaignId. Last state: $($campaign | ConvertTo-Json -Compress)"
}

$health = Invoke-RestMethod -Uri "$BaseUrl/health"
if ($health.status -ne "healthy") {
    throw "API health check did not return healthy."
}

$recipients = @()
for ($index = 1; $index -le 12; $index++) {
    $recipients += @{
        email = "worker$index@example.com"
        name = "Worker test recipient $index"
    }
}
$recipients += @{ email = "retry@example.invalid"; name = "Retry recipient" }
$recipients += @{ email = "RETRY@example.invalid"; name = "Duplicate recipient" }

$request = @{
    name = "System integration test $(Get-Date -Format o)"
    subject = "Integration test"
    body = "Test payload"
    recipients = $recipients
} | ConvertTo-Json -Depth 5

$campaign = Invoke-RestMethod -Method Post -Uri "$BaseUrl/campaigns" -ContentType "application/json" -Body $request
if ($campaign.recipientCount -ne 13) {
    throw "Expected duplicate recipients to be deduplicated; received $($campaign.recipientCount) deliveries."
}

Invoke-RestMethod -Method Post -Uri "$BaseUrl/campaigns/$($campaign.id)/start" | Out-Null
$firstAttempt = Wait-ForCampaign -CampaignId $campaign.id -Timeout $TimeoutSeconds -Condition {
    param($item)
    $item.pendingCount -eq 0 -and $item.sentCount -eq 12 -and $item.failedCount -eq 1
}
$deliveriesBeforeRetry = Invoke-RestMethod -Uri "$BaseUrl/campaigns/$($campaign.id)/deliveries?take=200"
$failedDelivery = $deliveriesBeforeRetry | Where-Object { $_.recipientEmail -eq "retry@example.invalid" }
if ($null -eq $failedDelivery) {
    throw "Could not find the failed delivery before retry."
}
$attemptsBeforeRetry = @(Invoke-RestMethod -Uri "$BaseUrl/campaigns/$($campaign.id)/deliveries/$($failedDelivery.id)/attempts" | ForEach-Object { $_ })
if ($attemptsBeforeRetry.Count -ne 1 -or $attemptsBeforeRetry[0].status -ne "Failed") {
    throw "Expected one failed attempt before retry."
}

Invoke-RestMethod -Method Post -Uri "$BaseUrl/campaigns/$($campaign.id)/retry" | Out-Null
$retried = Wait-ForCampaign -CampaignId $campaign.id -Timeout $TimeoutSeconds -Condition {
    param($item)
    $item.pendingCount -eq 0 -and $item.sentCount -eq 13 -and $item.failedCount -eq 0
}

$details = Invoke-RestMethod -Uri "$BaseUrl/campaigns/$($campaign.id)"
$list = Invoke-RestMethod -Uri "$BaseUrl/campaigns?take=200"
$attemptsAfterRetry = @(Invoke-RestMethod -Uri "$BaseUrl/campaigns/$($campaign.id)/deliveries/$($failedDelivery.id)/attempts" | ForEach-Object { $_ })
$deliveryJson = & curl.exe --fail --silent --show-error "$BaseUrl/campaigns/$($campaign.id)/deliveries?take=200"
if ($LASTEXITCODE -ne 0) {
    throw "Could not retrieve campaign deliveries."
}
$deliveries = $deliveryJson | ConvertFrom-Json
$nonSentCount = @($deliveries | Where-Object { $_.status -ne "Sent" }).Count
if (
    $details.status -ne "Completed" -or
    $list.total -lt 1 -or
    $deliveries.Count -ne 13 -or
    $nonSentCount -ne 0 -or
    $attemptsAfterRetry.Count -ne 2 -or
    $attemptsAfterRetry[0].status -ne "Failed" -or
    $attemptsAfterRetry[1].status -ne "Sent"
) {
    throw "Campaign list/detail/delivery/attempt history endpoints returned unexpected results."
}

Write-Output "PASS: campaign $($campaign.id) processed by the API and Worker fleet."
Write-Output "First attempt: Sent=$($firstAttempt.sentCount), Failed=$($firstAttempt.failedCount)"
Write-Output "After retry: Sent=$($retried.sentCount), Failed=$($retried.failedCount)"
