# Quick checks for the Part 2 queues and priority lane (Windows PowerShell / PowerShell 7).
# Needs the API running. usage: .\scripts\Test-Part2.ps1 [-Api http://localhost:5080]
param([string]$Api = "http://localhost:5080")

function Send-Packet($mac, $value) {
    $body = @{ macAddress = $mac; metricName = "SoilMoisture"; value = $value } | ConvertTo-Json
    Invoke-RestMethod -Method Post -Uri "$Api/api/stream/packets" -ContentType "application/json" -Body $body
}

Write-Host "1. Normal packet (should go to the standard FIFO lane)"
Send-Packet "AA:BB:CC:00:00:02" 60 | Format-List

Write-Host "2. Critical alert (moisture 12 percent, should go to the PRIORITY lane)"
Send-Packet "AA:BB:CC:00:00:02" 12 | Format-List

Write-Host "3. Burst: 300 normal packets then 1 critical at the back of the line"
$burst = Invoke-RestMethod -Method Post -Uri "$Api/api/stream/test/burst?count=300"
$burst | Format-List
Start-Sleep -Seconds 7

$stats = Invoke-RestMethod -Uri "$Api/api/stream/stats"
$crit = $stats.recentPriority | Where-Object { $_.enqueueSeq -eq $burst.criticalEnqueueSeq }
if ($crit) {
    Write-Host "Critical packet was enqueued as #$($crit.enqueueSeq) but processed as #$($crit.processSeq) -> it jumped the queue"
} else {
    Write-Host "Look at recentPriority:"
    $stats.recentPriority | Format-Table
}
