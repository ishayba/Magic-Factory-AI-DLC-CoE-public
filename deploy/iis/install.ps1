<#
  פורטל "מפעל הקסם" AI-DLC CoE – התקנה או עדכון על IIS (Windows Server 2019 ומעלה)

  אותו סקריפט משמש להתקנה בארגון ולבדיקה האוטומטית ב-GitHub Actions (job "iis" ב-ci.yml).

  דוגמה:
    .\install.ps1 -PackagePath C:\drop\aidlc-sync-iis -SiteName aidlc -Port 443 -HostName aidlc.corp.local `
                  -CertThumbprint <thumbprint> `
                  -Settings @{ 'Source__Mode'='AzureDevOps'; 'AzureDevOps__CollectionUrl'='https://tfs.corp.local/tfs/DefaultCollection' }

  סודות (Webhook__Secret, AzureDevOps__Pat, AzureAd__ClientSecret, Storage__Mongo__ConnectionString)
  מעבירים ב-Settings: הם נשמרים כמשתני סביבה של ה-Application Pool, לא בקבצים.
  דרישה מוקדמת: ASP.NET Core Hosting Bundle באותה גרסה של ‎.NET (מותקן אחרי IIS). -InstallHostingBundle מוריד ומתקין.
#>
[CmdletBinding()]
param(
  [Parameter(Mandatory)] [string] $PackagePath,
  [string] $SiteName = 'aidlc',
  [string] $InstallPath = "C:\inetpub\$SiteName",
  [int] $Port = 80,
  [string] $HostName = '',
  [string] $CertThumbprint = '',
  [hashtable] $Settings = @{},
  [switch] $InstallHostingBundle
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'   # Invoke-WebRequest איטי מאוד עם פס התקדמות
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
# מודול WebAdministration (והכונן IIS:) עובד במלואו רק ב-Windows PowerShell 5.1
if ($PSVersionTable.PSEdition -eq 'Core') { throw 'הריצו את הסקריפט ב-Windows PowerShell (powershell.exe), לא ב-PowerShell 7 (pwsh)' }
function Say($m) { Write-Host "`n== $m" -ForegroundColor Cyan }

# 1. IIS
Say 'IIS'
if (Get-Command Get-WindowsFeature -ErrorAction SilentlyContinue) {
  $features = 'Web-Server','Web-Default-Doc','Web-Static-Content','Web-Http-Errors','Web-Filtering','Web-Windows-Auth','Web-Mgmt-Console','Web-Scripting-Tools'
  $missing = $features | Where-Object { -not (Get-WindowsFeature $_).Installed }
  if ($missing) { Install-WindowsFeature -Name $missing | Out-Null; Write-Host "הותקנו: $($missing -join ', ')" } else { Write-Host 'IIS מותקן' }
} else {
  Write-Host 'לא Windows Server – מניח ש-IIS כבר מותקן'
}
Import-Module WebAdministration
# ה-web.config של האתר מגדיר אימות אנונימי + Windows; ב-IIS הסעיפים האלה נעולים כברירת מחדל (שגיאה 500.19)
$appcmdUnlock = Join-Path $env:windir 'System32\inetsrv\appcmd.exe'
foreach ($sec in 'anonymousAuthentication','windowsAuthentication') {
  & $appcmdUnlock unlock config -section:system.webServer/security/authentication/$sec | Out-Null
}
Write-Host 'סעיפי האימות שוחררו לעריכה ברמת האתר'

# 2. ASP.NET Core Module (מגיע עם ה-Hosting Bundle)
Say 'ASP.NET Core Hosting Bundle'
$ancm = Get-WebGlobalModule | Where-Object Name -eq 'AspNetCoreModuleV2'
if (-not $ancm) {
  if (-not $InstallHostingBundle) { throw 'ASP.NET Core Module לא מותקן. התקינו את ה-Hosting Bundle של ‎.NET 10, או הריצו עם -InstallHostingBundle' }
  $rel = Invoke-RestMethod 'https://builds.dotnet.microsoft.com/dotnet/release-metadata/10.0/releases.json' -UseBasicParsing
  $file = $rel.releases[0].'aspnetcore-runtime'.files | Where-Object name -eq 'dotnet-hosting-win.exe'
  $exe = Join-Path $env:TEMP 'dotnet-hosting-win.exe'
  Write-Host "מוריד $($file.url)"
  if (Get-Command curl.exe -ErrorAction SilentlyContinue) { curl.exe -sSfL --retry 3 -o $exe $file.url; if ($LASTEXITCODE -ne 0) { throw 'ההורדה נכשלה' } }
  else { Invoke-WebRequest $file.url -OutFile $exe -UseBasicParsing }
  Start-Process $exe -ArgumentList '/install','/quiet','/norestart' -Wait
  net stop was /y | Out-Null; net start w3svc | Out-Null
  if (-not (Get-WebGlobalModule | Where-Object Name -eq 'AspNetCoreModuleV2')) { throw 'ההתקנה של ה-Hosting Bundle לא הוסיפה את ASP.NET Core Module' }
}
Write-Host 'ASP.NET Core Module קיים'

# 3. קבצים (App_Data נשמר בעדכון)
Say "קבצים: $InstallPath"
$pool = $SiteName
if (Test-Path "IIS:\AppPools\$pool") { Stop-WebAppPool $pool -ErrorAction SilentlyContinue; Start-Sleep 2 }
New-Item -ItemType Directory -Force $InstallPath | Out-Null
robocopy $PackagePath $InstallPath /MIR /XD App_Data logs /NFL /NDL /NJH /NJS /NP | Out-Null
if ($LASTEXITCODE -ge 8) { throw "robocopy נכשל ($LASTEXITCODE)" }
New-Item -ItemType Directory -Force (Join-Path $InstallPath 'App_Data'), (Join-Path $InstallPath 'logs') | Out-Null

# 4. Application Pool: בלי .NET Framework, תמיד פעיל (העבודה ברקע רצה בתוך התהליך)
Say "Application Pool: $pool"
if (-not (Test-Path "IIS:\AppPools\$pool")) { New-WebAppPool $pool | Out-Null }
Set-ItemProperty "IIS:\AppPools\$pool" -Name managedRuntimeVersion -Value ''
Set-ItemProperty "IIS:\AppPools\$pool" -Name startMode -Value 'AlwaysRunning'
Set-ItemProperty "IIS:\AppPools\$pool" -Name processModel.idleTimeout -Value ([TimeSpan]::Zero)
Set-ItemProperty "IIS:\AppPools\$pool" -Name processModel.loadUserProfile -Value $true

# הרשאות: קריאה לאתר, כתיבה רק ל-App_Data ול-logs
$identity = "IIS AppPool\$pool"
icacls $InstallPath /grant "${identity}:(OI)(CI)RX" /T /Q | Out-Null
icacls (Join-Path $InstallPath 'App_Data') /grant "${identity}:(OI)(CI)M" /T /Q | Out-Null
icacls (Join-Path $InstallPath 'logs') /grant "${identity}:(OI)(CI)M" /T /Q | Out-Null

# משתני סביבה של ה-Application Pool (הגדרות וסודות)
$appcmd = Join-Path $env:windir 'System32\inetsrv\appcmd.exe'
$vars = @{ 'ASPNETCORE_ENVIRONMENT' = 'Production' }
foreach ($k in $Settings.Keys) { $vars[$k] = $Settings[$k] }
foreach ($k in $vars.Keys) {
  & $appcmd set config -section:system.applicationHost/applicationPools "/-[name='$pool'].environmentVariables.[name='$k']" /commit:apphost 2>$null | Out-Null
  & $appcmd set config -section:system.applicationHost/applicationPools "/+[name='$pool'].environmentVariables.[name='$k',value='$($vars[$k])']" /commit:apphost | Out-Null
  if ($LASTEXITCODE -ne 0) { throw "לא הצלחתי להגדיר את המשתנה $k" }
}
Write-Host "הוגדרו $($vars.Count) משתני סביבה (הערכים לא מודפסים)"

# 5. האתר
Say "אתר: $SiteName"
$protocol = if ($CertThumbprint) { 'https' } else { 'http' }
if (-not (Get-Website -Name $SiteName)) {
  New-Website -Name $SiteName -PhysicalPath $InstallPath -ApplicationPool $pool -Port $Port -HostHeader $HostName -Ssl:([bool]$CertThumbprint) | Out-Null
} else {
  Set-ItemProperty "IIS:\Sites\$SiteName" -Name physicalPath -Value $InstallPath
  Set-ItemProperty "IIS:\Sites\$SiteName" -Name applicationPool -Value $pool
}
if ($CertThumbprint) {
  $binding = Get-WebBinding -Name $SiteName -Protocol https
  $binding.AddSslCertificate($CertThumbprint, 'My')
}
try { Set-ItemProperty "IIS:\Sites\$SiteName" -Name applicationDefaults.preloadEnabled -Value $true } catch { Write-Host 'preload לא זמין (Application Initialization לא מותקן) – לא חובה' }

Start-WebAppPool $pool
Start-Website $SiteName

# 6. בדיקה
Say 'בדיקה'
$hostPart = if ($HostName) { $HostName } else { 'localhost' }
$url = "${protocol}://${hostPart}:$Port/api/health"
$ok = $false
for ($i = 0; $i -lt 30 -and -not $ok; $i++) {
  try { $h = Invoke-RestMethod $url -UseBasicParsing; $ok = $h.status -in 'ok','error'; } catch { Start-Sleep 2 }
}
if (-not $ok) { throw "השרת לא עונה ב-$url. בדקו את יומן האירועים (Application) ואת logs\stdout" }
Write-Host "✓ $url עונה. גרסה: $($h.version), אחסון: $($h.storage)" -ForegroundColor Green
