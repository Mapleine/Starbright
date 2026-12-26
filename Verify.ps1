# Run from a Windows desktop. No engine, models, network or GPU generation needed.
param([switch]$Scale)
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    $check = '.\Checks\bin\Release\net8.0-windows\Checks.exe'
    if (!(Test-Path -LiteralPath $check)) { throw 'Run .\Build.ps1 before verifying.' }
    function Invoke-StudioCheck([string[]]$Arguments) {
        Write-Host "Checks $($Arguments -join ' ')"
        & $check @Arguments
        if ($LASTEXITCODE -ne 0) { throw "Checks $($Arguments -join ' ') failed ($LASTEXITCODE)" }
    }
    Invoke-StudioCheck @('studio04')
    Invoke-StudioCheck @('preflight')
    Invoke-StudioCheck @('ui')
    foreach ($case in 'recovery','history062','original061','polish07','signature07','sky066','preflight') {
        Invoke-StudioCheck @('ui',$case)
    }
    if ($Scale) { Invoke-StudioCheck @('ui','scale') }
    Write-Host 'PASS offline Starbright verification'
}
finally { Pop-Location }
