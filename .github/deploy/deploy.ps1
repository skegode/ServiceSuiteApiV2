# Deploys a ServiceSuiteApiV2 publish package to its IIS application on the server.
# Called over SSH by .github/workflows/deploy.yml.
# - Backs up the current site (except wwwroot) to C:\deploy\<AppPool>-<timestamp>\backup
# - Takes the app offline (app_offline.htm) so IIS releases the DLLs
# - Copies the new build over the site WITHOUT deleting anything and WITHOUT touching
#   server-side config (appsettings*.json, web.config, App.Config, *.dll.config)
# - Keeps the last 5 deploy folders
param(
    [Parameter(Mandatory)] [string] $Package,
    [Parameter(Mandatory)] [string] $SitePath,
    [Parameter(Mandatory)] [string] $AppPool
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

if (-not (Test-Path "$SitePath\ServiceSuiteApiV2.dll")) { throw "Site path $SitePath does not look like a ServiceSuiteApiV2 site" }

$ts = Get-Date -Format 'yyyyMMdd-HHmmss'
$work = "C:\deploy\$AppPool-$ts"
New-Item -ItemType Directory -Path "$work\new" -Force | Out-Null

Write-Host "Extracting $Package"
tar -xzf $Package -C "$work\new"
if ($LASTEXITCODE -ne 0) { throw "tar failed ($LASTEXITCODE)" }
if (-not (Test-Path "$work\new\ServiceSuiteApiV2.dll")) { throw 'Package has no ServiceSuiteApiV2.dll' }

Write-Host "Backing up $SitePath -> $work\backup"
robocopy $SitePath "$work\backup" /E /XD wwwroot logs /R:1 /W:1 /NFL /NDL /NJH /NJS /NP | Out-Null
if ($LASTEXITCODE -ge 8) { throw "Backup failed (robocopy $LASTEXITCODE)" }

$offline = Join-Path $SitePath 'app_offline.htm'
Set-Content -Path $offline -Value '<html><body style="font-family:sans-serif"><h3>Updating ServiceSuiteApiV2 - back in a minute.</h3></body></html>'
Start-Sleep -Seconds 5
try {
    Write-Host "Copying new build -> $SitePath"
    robocopy "$work\new" $SitePath /E /R:5 /W:3 /XF appsettings.json appsettings.*.json web.config App.Config *.dll.config app_offline.htm /NFL /NDL /NJH /NP
    $rc = $LASTEXITCODE
}
finally {
    Remove-Item $offline -Force -ErrorAction SilentlyContinue
}
if ($rc -ge 8) { throw "Copy failed (robocopy $rc). Restore from $work\backup" }

Remove-Item $Package -Force -ErrorAction SilentlyContinue
Remove-Item "$work\new" -Recurse -Force -ErrorAction SilentlyContinue
Get-ChildItem 'C:\deploy' -Directory -Filter "$AppPool-*" | Sort-Object Name -Descending | Select-Object -Skip 5 |
    Remove-Item -Recurse -Force -ErrorAction SilentlyContinue

Write-Host "Deployed to $SitePath ($AppPool). Backup: $work\backup"
