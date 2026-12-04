$ErrorActionPreference = 'Stop'

$sourceDir = $PSScriptRoot
$targetDir = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'My Games\Terraria\tModLoader\ModSources\CraftFlow'

Write-Host "Syncing CraftFlow to: $targetDir" -ForegroundColor Cyan
if (Test-Path $targetDir) {
    Remove-Item -Path $targetDir -Recurse -Force
}
New-Item -ItemType Directory -Path $targetDir -Force | Out-Null

Get-ChildItem -Path $sourceDir -Force | Where-Object {
    $_.Name -notin @('bin', 'obj', '.vs', '.git', '.idea', 'Sync-ModSources.ps1')
} | ForEach-Object {
    Copy-Item -Path $_.FullName -Destination $targetDir -Recurse -Force
}

Write-Host "Done! Open tModLoader -> Workshop -> Develop Mods -> Build + Reload, then click Publish!" -ForegroundColor Green
