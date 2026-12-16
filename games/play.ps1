# Starts the Battalion server (with the Ripple editor on http://localhost:5050) and one or more Godot clients.
#   .\games\play.ps1                  server + 1 client
#   .\games\play.ps1 -Clients 2       server + 2 clients (two players on this PC)
#   .\games\play.ps1 -Clients 0       server only (others join with: -Join <server ip>)
#   .\games\play.ps1 -Join 192.168.1.20 -Clients 1    a client for someone else's server
#   .\games\play.ps1 -UiTest           the UI test area: nobody shoots; you and six bots (no windows) stand 250 m before Red's first line,
#                                     pinging, lasing, spotting, holding the map out, one of them downed and a medic getting him up
param(
    [int]$Clients = 1,
    [string]$Join = "",
    [switch]$UiTest,
    [string]$Godot = "$env:USERPROFILE\Downloads\Godot_v4.4.1-stable_mono_win64\Godot_v4.4.1-stable_mono_win64\Godot_v4.4.1-stable_mono_win64.exe"
)
$root = Split-Path -Parent $PSScriptRoot
$client = Join-Path $PSScriptRoot "battalion-client"
$host_ = "127.0.0.1"

if ($Join -eq "") {
    Get-Process ripple -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Process -FilePath "dotnet" -ArgumentList "run -c Release --project `"$root\src\Ripple.Cli`" -- run `"$root\games\battalion`" --serve 7777 --tick-rate 20 --editor --port 5050" -WorkingDirectory $root
    Write-Host "Server starting: game on udp 7777, editor on http://localhost:5050"
    # dotnet run may rebuild first: wait for the editor port (the game socket opens with it), up to 2 minutes.
    $deadline = (Get-Date).AddMinutes(2)
    while (-not (Get-NetTCPConnection -LocalPort 5050 -State Listen -ErrorAction SilentlyContinue) -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 500 }
    Start-Sleep -Seconds 1
} else { $host_ = $Join }

Push-Location $client
dotnet build -nologo -v q | Out-Null
if (-not (Test-Path ".godot\global_script_class_cache.cfg")) { & $Godot --headless --path . --import | Out-Null }
Pop-Location
$ui = if ($UiTest) { " --ui-test 1" } else { "" }
for ($i = 1; $i -le $Clients; $i++) {
    # each client runs its own logic editor: http://localhost:5051 for the first, 5052 for the second, ...
    Start-Process -FilePath $Godot -ArgumentList "--path `"$client`" -- --host $host_ --port 7777 --name player$i --editor-port $(5050 + $i)$ui"
}
if ($UiTest) {
    # the bots of the UI test area, without windows (logic editors on 5071 and up)
    $bots = @(@("Lead", "ui", "leader"), @("Doc", "ui", "medic"), @("Gunner", "ui", "mg"), @("Tank", "ui", "at"), @("Scout", "ui", "rifle"), @("Hurt", "hurt", "rifle"))
    for ($b = 0; $b -lt $bots.Count; $b++) {
        Start-Process -FilePath $Godot -WindowStyle Hidden -ArgumentList "--headless --path `"$client`" -- --host $host_ --port 7777 --name $($bots[$b][0]) --bot $($bots[$b][1]) --kit $($bots[$b][2]) --editor-port $(5071 + $b) --ui-test 1"
    }
}
