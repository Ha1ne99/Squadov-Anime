$env:DOTNET_CLI_TELEMETRY_OPTOUT = "1"
Write-Host "Starting Squadov-Anime on http://localhost:5050 ..."
dotnet run --urls "http://localhost:5050"
