[CmdletBinding()]
param([switch]$Check, [switch]$Package)
$ErrorActionPreference = 'Stop'
Push-Location -LiteralPath $PSScriptRoot
try {
    dotnet build src/Shiyi.csproj -c Release --nologo
    if ($LASTEXITCODE) { throw '拾译构建失败' }
    $release = Join-Path $PSScriptRoot '.build/Shiyi/bin/Release/net48'
    $outDir = New-Item -Path (Join-Path $PSScriptRoot 'dist') -ItemType Directory -Force
    $program = Join-Path $release 'Shiyi.exe'
    $files = @($program, (Join-Path $release 'Shiyi.exe.config'))
    if (-not $Package) {
        Copy-Item -LiteralPath $files -Destination $outDir.FullName
    }
    if ($Check) {
        dotnet build tests/Checks.csproj -c Release --nologo
        if ($LASTEXITCODE) { throw '验收程序构建失败' }
        & (Join-Path $PSScriptRoot '.build/Checks/bin/Release/net48/Checks.exe')
        if ($LASTEXITCODE) { throw '验收失败' }
    }
    if ($Package) {
        $version = (Get-Item -LiteralPath $program).VersionInfo.ProductVersion.Split('+')[0]
        $archive = Join-Path $outDir.FullName "Shiyi-$version-win-x64.zip"
        $draft = Join-Path $release ([Guid]::NewGuid().ToString('N') + '.zip')
        try {
            $files += Join-Path $PSScriptRoot 'docs/快速开始.txt'
            Compress-Archive -LiteralPath $files -DestinationPath $draft -CompressionLevel Optimal
            Move-Item -LiteralPath $draft -Destination $archive -Force
        } finally {
            if (Test-Path -LiteralPath $draft) { Remove-Item -LiteralPath $draft }
        }
        Write-Output $archive
    }
} finally { Pop-Location }
