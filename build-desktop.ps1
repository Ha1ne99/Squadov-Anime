$ErrorActionPreference = "Stop"

$outDir = Join-Path $PSScriptRoot "dist\SquadovAnime"
if (Test-Path $outDir) { Remove-Item $outDir -Recurse -Force }

Write-Host "Publishing SquadovAnime.exe ..."
dotnet publish "$PSScriptRoot\SquadovFilms.csproj" `
  -c Release `
  -r win-x64 `
  --self-contained true `
  -p:UseAppHost=true `
  -p:OutputType=WinExe `
  -p:AssemblyName=SquadovAnime `
  -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true `
  -o $outDir

Write-Host "Done! Run: $outDir\SquadovAnime.exe"
