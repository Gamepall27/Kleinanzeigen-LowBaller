# Gibt den LowBaller-Dienst (127.0.0.1:5080) per "tailscale serve" im eigenen Tailnet frei (HTTPS, nur Tailnet)
# und schreibt die Adresse in die Datei $Out, damit das Setup sie anzeigen kann.
param([Parameter(Mandatory = $true)][string]$Out, [int]$Port = 5080)

$ErrorActionPreference = 'Stop'
$candidates = @("$env:ProgramFiles\Tailscale\tailscale.exe", "${env:ProgramFiles(x86)}\Tailscale\tailscale.exe")
$tailscale = $candidates | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $tailscale) { $tailscale = (Get-Command tailscale.exe -ErrorAction SilentlyContinue).Source }
if (-not $tailscale) { [IO.File]::WriteAllText($Out, 'NOTAILSCALE'); exit 2 }

try {
    & $tailscale serve --bg $Port | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "tailscale serve endete mit Code $LASTEXITCODE" }
    $status = & $tailscale status --json | ConvertFrom-Json
    $name = $status.Self.DNSName.TrimEnd('.')
    [IO.File]::WriteAllText($Out, "https://$name")
    exit 0
} catch {
    [IO.File]::WriteAllText($Out, "Fehler: $_")
    exit 1
}
