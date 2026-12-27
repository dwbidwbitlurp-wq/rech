$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Speech
$s=New-Object System.Speech.Synthesis.SpeechSynthesizer
$s.SelectVoice('Microsoft Irina Desktop')
$fmt=New-Object System.Speech.AudioFormat.SpeechAudioFormatInfo(16000,[System.Speech.AudioFormat.AudioBitsPerSample]::Sixteen,[System.Speech.AudioFormat.AudioChannel]::Mono)
$mem=New-Object System.IO.MemoryStream
$s.SetOutputToAudioStream($mem,$fmt)
$s.Speak('Привет, мир. Это проверка локальной диктовки. Сегодня в пять часов у нас встреча. Всё работает без интернета.')
$s.Dispose()
[IO.File]::WriteAllBytes((Join-Path $PSScriptRoot 'sample.pcm'), $mem.ToArray())
