# Lädt das KI-Modell während der Installation vor, damit der erste Marktwert-Check nicht auf einen
# mehrere GB großen Download warten muss. Wird vom Setup in einem sichtbaren Fenster gestartet.
param(
    [Parameter(Mandatory = $true)][string]$Ollama,
    [Parameter(Mandatory = $true)][string]$Models,
    [string]$Model = 'qwen3.5:4b',
    [int]$Port = 11434
)

$ErrorActionPreference = 'Stop'
$Host.UI.RawUI.WindowTitle = 'LowBaller: KI-Modell wird geladen'
$env:OLLAMA_MODELS = $Models
$env:OLLAMA_HOST = "127.0.0.1:$Port"
New-Item -ItemType Directory -Force -Path $Models | Out-Null

Write-Host "LowBaller lädt jetzt das KI-Modell $Model herunter (einmalig, mehrere GB)."
Write-Host 'Das Fenster schließt sich danach von selbst.'
Write-Host ''

$started = $null
try {
    try {
        Invoke-RestMethod -Uri "http://127.0.0.1:$Port/api/version" -TimeoutSec 2 | Out-Null
    } catch {
        $started = Start-Process -FilePath $Ollama -ArgumentList 'serve' -WindowStyle Hidden -PassThru
        for ($i = 0; $i -lt 60; $i++) {
            Start-Sleep -Milliseconds 500
            try { Invoke-RestMethod -Uri "http://127.0.0.1:$Port/api/version" -TimeoutSec 2 | Out-Null; break } catch { }
        }
    }

    & $Ollama pull $Model
    if ($LASTEXITCODE -ne 0) { throw "ollama pull endete mit Code $LASTEXITCODE" }
    Write-Host ''
    Write-Host 'Fertig.'
    exit 0
} catch {
    Write-Host ''
    Write-Host "Das Modell konnte nicht geladen werden: $_" -ForegroundColor Red
    Write-Host 'Kein Problem: LowBaller lädt es beim ersten Marktwert-Check nach.'
    Start-Sleep -Seconds 8
    exit 1
} finally {
    if ($started) { Stop-Process -Id $started.Id -Force -ErrorAction SilentlyContinue; Get-Process ollama* -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$(Split-Path $Ollama)*" } | Stop-Process -Force -ErrorAction SilentlyContinue }
}
