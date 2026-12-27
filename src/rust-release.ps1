# SPDX-License-Identifier: GPL-3.0-or-later
# Use Cargo's argument separator, not space splitting: Windows user names may include spaces.
$ErrorActionPreference='Stop'
Set-Location (Join-Path $PSScriptRoot 'engine')
$sysroot=(& rustc --print sysroot)
if($LASTEXITCODE -or !$sysroot){throw 'Rust MSVC toolchain required'}
$flags=@('-C','target-feature=+crt-static','-C','link-arg=/Brepro',
    "--remap-path-prefix=$env:USERPROFILE=user", "--remap-path-prefix=$sysroot=rust", "--remap-path-prefix=$pwd=engine")
$env:CARGO_ENCODED_RUSTFLAGS=$flags -join [char]31
& cargo build --locked --offline --release
if($LASTEXITCODE){exit $LASTEXITCODE}
$binary=[IO.File]::ReadAllBytes("$pwd\target\release\rech-asr.exe")
foreach($codec in @([Text.Encoding]::UTF8,[Text.Encoding]::Unicode)){
    $text=$codec.GetString($binary)
    if($text -match '(?i)[a-z]:[\\/](users|documents and settings)[\\/]' -or $text.Contains($env:USERPROFILE)){throw 'Build embeds a local path.'}
}
