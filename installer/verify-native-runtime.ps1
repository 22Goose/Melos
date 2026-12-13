# Validate existing output too, including -SkipPublish and the local relaunch path.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$PublishDir)

$ErrorActionPreference = 'Stop'
$projectFile = Join-Path $PSScriptRoot '..\src\AFMediaBar\AFMediaBar.csproj'
[xml]$project = Get-Content -LiteralPath $projectFile -Raw -Encoding UTF8
$required = @($project.SelectNodes('/Project/ItemGroup/MelosNativeRuntime') | ForEach-Object { $_.Include })
if ($required.Count -eq 0) { throw "No native runtime files declared in $projectFile." }
if (Test-Path -LiteralPath (Join-Path $PublishDir 'AFMediaBar.dll')) {
    throw "Managed assembly 'AFMediaBar.dll' leaked outside the single-file bundle in '$PublishDir'."
}
foreach ($name in $required) {
    $path = Join-Path $PublishDir $name
    if (!(Test-Path -LiteralPath $path -PathType Leaf) -or (Get-Item -LiteralPath $path).Length -eq 0) {
        throw "Missing or empty native runtime file '$path'."
    }
}
# Inno and the local relaunch script copy all root DLLs. Do not ship old files from a reused output directory.
$extra = @(Get-ChildItem -LiteralPath $PublishDir -File -Force -Filter '*.dll' |
    Where-Object { $_.Name -notin $required } | ForEach-Object Name)
if ($extra.Count) {
    throw "Unexpected native runtime files in '$PublishDir': $($extra -join ', '). Publish to a clean directory or update MelosNativeRuntime."
}
