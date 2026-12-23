param([string]$BaseUrl = 'http://localhost:18080')
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path $PSScriptRoot -Parent
$settings = @{}
foreach ($line in Get-Content -LiteralPath (Join-Path $projectRoot '.env')) {
    if ($line -match '^([^#=]+)=(.*)$') { $settings[$Matches[1]] = $Matches[2] }
}
$session = New-Object Microsoft.PowerShell.Commands.WebRequestSession
$csrf = Invoke-RestMethod "$BaseUrl/api/auth/csrf" -WebSession $session
$headers = @{ 'X-CSRF-TOKEN' = $csrf.token }
Invoke-RestMethod "$BaseUrl/api/auth/login" -Method Post -WebSession $session -Headers $headers -ContentType 'application/json' -Body (@{email=$settings.BOOTSTRAP_EMAIL;password=$settings.BOOTSTRAP_PASSWORD} | ConvertTo-Json) | Out-Null
$csrf = Invoke-RestMethod "$BaseUrl/api/auth/csrf" -WebSession $session
$headers['X-CSRF-TOKEN'] = $csrf.token
function Send-Json([string]$Path, $Body, [string]$Method = 'Post') {
    Invoke-RestMethod "$BaseUrl$Path" -Method $Method -WebSession $session -Headers $headers -ContentType 'application/json; charset=utf-8' -Body ($Body | ConvertTo-Json -Depth 10)
}
$suffix = [guid]::NewGuid().ToString('N').Substring(0,8)
$post = Send-Json '/api/posts' @{name="Demo post $suffix";description='Smoke test'}
$work = Send-Json '/api/work-types' @{name="Diagnostics $suffix";defaultDurationMinutes=60}
$vehicle = Send-Json '/api/vehicles' @{brand='Demo';model='Test vehicle'}
$hours = @(1..7 | ForEach-Object { @{dayOfWeek=$_;startTime='08:00:00';endTime='20:00:00'} })
Send-Json "/api/posts/$($post.id)/settings" @{isActive=$true;workTypeIds=@($work.id);workingHours=$hours} 'Put' | Out-Null
$tomorrow = [DateTimeOffset]::UtcNow.AddDays(1).ToString('yyyy-MM-dd')
$start = "${tomorrow}T07:00:00Z" # 10:00 Europe/Moscow
$maintenance = Send-Json '/api/maintenance' @{vehicleId=$vehicle.id;comment='Smoke test';works=@(@{workTypeId=$work.id});slots=@(@{postId=$post.id;startsAt=$start;workTypeIds=@($work.id)})}
$schedule = Invoke-RestMethod "$BaseUrl/api/schedule?from=${tomorrow}T00:00:00Z&to=${tomorrow}T23:59:00Z" -WebSession $session
$row = $schedule.posts | Where-Object { $_.id -eq $post.id }
if ($row.slots.Count -ne 1) { throw 'Created slot is absent from schedule.' }
Write-Output "Smoke passed. Maintenance=$($maintenance.id), post=$($post.id), startsAt=$start"
