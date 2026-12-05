# Grava o estado da placa NVIDIA a cada segundo, para ver o que houve na hora da tela preta (seção 109 do guia).
# Uso: powershell -ExecutionPolicy Bypass -File ferramentas\gpu-log.ps1   (Ctrl+C para parar)
# Cada linha é escrita e o arquivo fechado na hora: se a placa cair, o arquivo tem tudo até o último segundo.
param([int]$Intervalo = 1)

$pasta = Join-Path $env:USERPROFILE 'autorama-gpu-log'
New-Item -ItemType Directory -Force $pasta | Out-Null
$arq = Join-Path $pasta ("gpu-{0:yyyy-MM-dd_HH-mm}.csv" -f (Get-Date))
$campos = 'timestamp,temperature.gpu,temperature.memory,power.draw,power.limit,clocks.gr,clocks.mem,fan.speed,utilization.gpu,memory.used,pstate,clocks_event_reasons.active,clocks_event_reasons.hw_slowdown,clocks_event_reasons.hw_thermal_slowdown,clocks_event_reasons.hw_power_brake_slowdown,clocks_event_reasons.sw_thermal_slowdown'

"$campos,jogo" | Out-File -Encoding utf8 $arq
Write-Host "Gravando em $arq (Ctrl+C para parar)"
while ($true) {
    $l = (& nvidia-smi --query-gpu=$campos --format=csv,noheader,nounits 2>&1) -join ' '
    $jogo = if (Get-Process AutoramaMania, Unity -ErrorAction SilentlyContinue) { 'sim' } else { 'nao' }
    Add-Content -Encoding utf8 $arq "$l,$jogo"
    Start-Sleep -Seconds $Intervalo
}
