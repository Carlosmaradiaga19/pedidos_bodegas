param(
    [string]$ProjectPath = ".\PedidosBodegasNetFull.csproj",
    [string]$OutputPath = ".\publish"
)

$ErrorActionPreference = "Stop"

dotnet restore $ProjectPath
dotnet publish $ProjectPath -c Release -o $OutputPath
Write-Host "Publicado en: $OutputPath" -ForegroundColor Green
