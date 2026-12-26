# Exercise a clean Windows extract without invoking Python or modifying an existing installation.
param([string]$Archive=(Join-Path $PSScriptRoot '..\release\Starbright-Windows.zip'))
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$previous=$env:STARBRIGHT_COMFY_ROOT
$target=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot ('..\.work\Package check '+[guid]::NewGuid().ToString('N'))))
try {
    $env:STARBRIGHT_COMFY_ROOT=$null
    $zip=[System.IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $Archive).Path)
    try {
        $expected='Starbright.exe','Starbright.dll','Starbright.deps.json','Starbright.runtimeconfig.json','QuickStart.html','README.md'
        if(Test-Path -LiteralPath (Join-Path $PSScriptRoot '..\LICENSE')) { $expected+='LICENSE','NOTICE.txt' }
        if(Compare-Object $expected $zip.Entries.FullName) { throw 'Unexpected archive contents' }
    } finally { $zip.Dispose() }
    Expand-Archive -LiteralPath $Archive -DestinationPath $target
    function Invoke-PackagedStudio([string]$Command,[string]$Label,[int]$ExpectedCode=0,[string]$InputPath='unused') {
        $output=Join-Path $target "$Label.json"
        & (Join-Path $target 'Starbright.exe') $Command $InputPath $output | Out-Null
        if($LASTEXITCODE -ne $ExpectedCode) { throw "Unexpected exit code for $Label ($LASTEXITCODE)" }
        Get-Content -LiteralPath $output -Raw -Encoding utf8 | ConvertFrom-Json
    }
    $catalog=Invoke-PackagedStudio catalog catalog
    if($catalog.profiles.Count -ne 3) { throw 'Incomplete catalog' }
    if (!(Test-Path -LiteralPath (Join-Path $PSScriptRoot '..\LICENSE'))) {
        Write-Host 'PASS workstation archive contents and CLI catalog. Test portable lookup in the public checkout.'
        return
    }
    $runtime=Join-Path $target 'Runtime with spaces'
    $env:STARBRIGHT_COMFY_ROOT=$runtime
    $inventory=Invoke-PackagedStudio inventory automatic
    if($inventory.Count -ne 11 -or ($inventory | Where-Object installed) -or !$inventory[0].file.StartsWith($runtime)) { throw 'Bad automatic paths' }
    $models=New-Item -ItemType Directory -Path (Join-Path $target 'Models\loras')
    $weight='Anima-Gem-2.9B-Turbo-LoRA.safetensors'
    New-Item -ItemType File -Path (Join-Path $models.FullName $weight) | Out-Null
    if(@((Invoke-PackagedStudio inventory adjacent) | Where-Object installed).Count -ne 1) { throw 'Adjacent models missing' }
    $config=Join-Path $target 'Starbright.paths.json'
    $custom=Join-Path $target 'External models'
    @{ComfyFolder=$runtime;ModelsFolder=$custom}|ConvertTo-Json|Set-Content -LiteralPath $config -Encoding utf8
    $configured=Invoke-PackagedStudio inventory custom
    if(!$configured[0].file.StartsWith($custom) -or ($configured | Where-Object installed)) { throw 'Overrides ignored' }
    $request=Join-Path $target 'valid request.json'
    '[{"Prompt":"Garden"}]' | Set-Content -LiteralPath $request -Encoding utf8
    $failure=Invoke-PackagedStudio render missing 1 $request
    if($failure.error -notmatch 'ComfyUI' -or (Test-Path -LiteralPath (Join-Path $target 'Gallery'))) { throw 'Missing engine should fail before painting' }
    '{' | Set-Content -LiteralPath $config -Encoding utf8
    if((Invoke-PackagedStudio inventory corrupt 1).error -notmatch 'Starbright.paths.json') { throw 'Expected invalid settings report' }
    & (Join-Path $target 'Starbright.exe') inventory unused (Join-Path $target 'catalog.json') | Out-Null
    if($LASTEXITCODE -ne 2 -or (Get-Content -LiteralPath (Join-Path $target 'catalog.json') -Raw|ConvertFrom-Json).profiles.Count -ne 3) { throw 'Existing report was replaced' }
    Write-Host "PASS archive contents, CLI catalog, folder precedence, missing runtime, invalid configuration, report collision. Evidence in $target"
} finally { $env:STARBRIGHT_COMFY_ROOT=$previous }
