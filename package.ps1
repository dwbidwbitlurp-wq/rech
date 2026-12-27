# SPDX-License-Identifier: GPL-3.0-or-later
# Run from a clean working copy on Windows x64 after building the two executables.
$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
Add-Type -AssemblyName System.IO.Compression,System.IO.Compression.FileSystem
$project=$PSScriptRoot
$dest=Join-Path $project 'dist'
if(!(Test-Path -LiteralPath $dest)){New-Item $dest -ItemType Directory | Out-Null}
$dir=Join-Path $dest ('build-'+[guid]::NewGuid().ToString('N'))
$models=Join-Path $dir 'models'
New-Item $models -ItemType Directory -Force | Out-Null
$files=[ordered]@{RechExe='Rech.exe';AsrExe='rech-asr.exe';RechIco='rech.ico';LiveIco='live.ico';RechTxt='Речь.txt';RechTxtEn='Rech.txt';GPL='LICENSE';Notice='THIRD_PARTY_NOTICES.md';Silero='LICENSE-Silero.txt'}
$code=@('internal static class BuildHashes {','internal const string HistoryArguments="--history";')
foreach($key in $files.Keys){
    $name=$files[$key];$src=if($key -eq 'Silero'){"docs/$name"}else{$name}
    $p=Join-Path $dir $name
    Copy-Item -LiteralPath $src -Destination $p
    $code+='internal const string '+$key+'="'+(Get-FileHash -LiteralPath $p -Algorithm SHA256).Hash+'";'
}
$code+='}'
foreach($name in 'en-ru-uk.tzf','silero_vad.onnx','tinypar.tpar'){
    $src="weights/$name.gz";$destModel=Join-Path $models $name
    $summed=(Get-FileHash $src).Hash+'  '+$src
    if((Get-Content 'weights.sha256') -notcontains $summed){throw "Checksum of $src"}
    $stream=[IO.File]::OpenRead((Join-Path $project $src))
    try{$zip=New-Object IO.Compression.GZipStream($stream,[IO.Compression.CompressionMode]::Decompress)
        try{$to=[IO.File]::Create($destModel);try{$zip.CopyTo($to)}finally{$to.Dispose()}}finally{$zip.Dispose()}
    }finally{$stream.Dispose()}
    if((Get-Content 'models.sha256') -notcontains ((Get-FileHash $destModel).Hash+'  models/'+$name)){throw "Checksum of model $name"}
}
$code | Set-Content -Encoding ASCII -LiteralPath 'setup\BuildHashes.cs'
if(Test-Path 'setup\Setup.exe'){throw 'Move the previous setup/Setup.exe before rebuilding.'}
& .\setup\build-setup.cmd
if($LASTEXITCODE){throw 'Setup failed'}
Move-Item setup\Setup.exe (Join-Path $dir 'Setup.exe')
$csc="$env:SystemRoot\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $csc /nologo /codepage:65001 /platform:x64 /target:exe /main:TestInstall /r:System.Windows.Forms.dll,System.Drawing.dll,Microsoft.CSharp.dll /out:setup\TestInstall.exe setup\Setup.cs setup\BuildHashes.cs setup\TestInstall.cs
if($LASTEXITCODE){throw 'Installer test build failed'}
& .\setup\TestInstall.exe $dir
if($LASTEXITCODE){throw 'Installer test failed'}
$asset='Rech-2.3.0-win-x64.zip'
$out=Join-Path $dest $asset
if(Test-Path $out){throw 'Archive already exists.'}
# Forward slashes also allow inspecting this Windows package from other systems.
$archive=[IO.Compression.ZipFile]::Open($out,[IO.Compression.ZipArchiveMode]::Create)
try {
    foreach($file in (Get-ChildItem -LiteralPath $dir -File -Recurse | Sort-Object FullName)){
        $entry=$file.FullName.Substring($dir.Length+1).Replace('\','/')
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,$file.FullName,$entry,[IO.Compression.CompressionLevel]::Optimal)|Out-Null
    }
}finally{$archive.Dispose()}
((Get-FileHash $out).Hash.ToLowerInvariant()+'  '+$asset)|Set-Content (Join-Path $dest 'SHA256SUMS.txt') -Encoding ASCII
Write-Output $dir
Get-Content (Join-Path $dest 'SHA256SUMS.txt')
