# Use the unpacked models from the verified release staging directory for local tests.
$ErrorActionPreference='Stop'
Set-Location (Join-Path $PSScriptRoot '..\..')
$here=(Get-Location).Path
if(!(Test-Path -LiteralPath 'models')){
    $build=Get-ChildItem -LiteralPath 'dist' -Directory -Filter 'build-*'|Sort-Object LastWriteTime -Descending|Select-Object -First 1
    if(!$build){throw 'Run build.cmd first'}
    Copy-Item -Recurse -LiteralPath (Join-Path $build.FullName 'models') -Destination 'models'
}
foreach($s in Get-Content models.sha256){
    $digest,$name=$s -split '  ',2
    if((Get-FileHash -LiteralPath $name).Hash -ne $digest){throw 'Invalid model'}
}
