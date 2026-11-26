$ErrorActionPreference = "Stop"

$RootDir = Split-Path -Parent $PSScriptRoot
$DataDir = Join-Path $RootDir "data"
$PortFile = Join-Path $DataDir "server.port"
$WpfCsPath = Join-Path $PSScriptRoot "WpfApp.cs"

if (-not (Test-Path $WpfCsPath)) {
  throw "WpfApp.cs not found at $WpfCsPath"
}

New-Item -ItemType Directory -Path $DataDir -Force | Out-Null
if (Test-Path $PortFile) { Remove-Item $PortFile -Force -ErrorAction SilentlyContinue }

# 1. 启动 Node 后端服务
$nodeProc = Start-Process -FilePath "node" `
  -ArgumentList @("src/server.mjs", "--port-file", $PortFile) `
  -WorkingDirectory $RootDir `
  -WindowStyle Hidden `
  -PassThru

$port = $null
for ($i = 0; $i -lt 40; $i++) {
  if ($nodeProc.HasExited) {
    throw "Backend server exited unexpectedly."
  }
  if (Test-Path $PortFile) {
    $raw = (Get-Content $PortFile -Raw).Trim()
    if ($raw -match '^\d+$') {
      $port = [int]$raw
      break
    }
  }
  Start-Sleep -Milliseconds 250
}
if (-not $port) {
  Stop-Process -Id $nodeProc.Id -Force -ErrorAction SilentlyContinue
  throw "Timed out waiting for server port."
}

$baseUrl = "http://127.0.0.1:$port"

try {
  # 2. 编译并启动原生 WPF 分层透明悬浮窗
  $csCode = [System.IO.File]::ReadAllText($WpfCsPath, [System.Text.Encoding]::UTF8)
  Add-Type -TypeDefinition $csCode -ReferencedAssemblies @(
    "PresentationFramework",
    "PresentationCore",
    "WindowsBase",
    "System.Xaml",
    "System.Web.Extensions",
    "System.Windows.Forms",
    "System.Drawing"
  )

  [AgyWpf.AgyOverlayApp]::Run($baseUrl)
}
finally {
  try {
    Invoke-RestMethod -Uri "$baseUrl/api/shutdown" -Method Post -TimeoutSec 2 -ErrorAction SilentlyContinue | Out-Null
  } catch {}
  if ($nodeProc -and -not $nodeProc.HasExited) {
    Stop-Process -Id $nodeProc.Id -Force -ErrorAction SilentlyContinue
  }
  if (Test-Path $PortFile) { Remove-Item $PortFile -Force -ErrorAction SilentlyContinue }
}
