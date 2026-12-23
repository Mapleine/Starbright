param([string]$Sdk="dotnet")
$ErrorActionPreference="Stop"
Push-Location $PSScriptRoot
try {
    $local=Join-Path $HOME 'AppData\Local\dotnet10\dotnet.exe'
    if ($Sdk -eq "dotnet" -and (Test-Path -LiteralPath $local)) { $Sdk=$local }
    $env:DOTNET_CLI_HOME=Join-Path $PSScriptRoot ".work"
    $env:DOTNET_CLI_TELEMETRY_OPTOUT=1
    $env:DOTNET_NOLOGO=1
    $sources=@()
    if (Test-Path -LiteralPath '.work/feed') { $sources=@('--source','.work/feed') }
    & $Sdk restore Checks --packages .work/packages @sources
    if ($LASTEXITCODE) { throw "Restore failed" }
    & $Sdk build Checks -c Release --no-restore
    if ($LASTEXITCODE) { throw "Build failed" }
    & $Sdk publish Starbright -c Release --no-restore --no-build -o release/Starbright
    if ($LASTEXITCODE) { throw "Publish failed" }
    Copy-Item -LiteralPath README.md,LICENSE,NOTICE.txt -Destination release/Starbright
    # Only application files, even after someone has created a Gallery.
    $files=Get-ChildItem -LiteralPath release/Starbright -File | Where-Object Name -In 'Starbright.dll','Starbright.exe','Starbright.deps.json','Starbright.runtimeconfig.json','README.md','LICENSE','NOTICE.txt'
    if($files.Count -ne 7){throw "Missing release files"}
    Compress-Archive -LiteralPath $files.FullName -DestinationPath release/Starbright-Windows.zip -Force
} finally { Pop-Location }
