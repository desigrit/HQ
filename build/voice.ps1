$ErrorActionPreference="Stop"
if ($env:GITHUB_ACTIONS -ne 'true') { throw "Run the audio check in isolated CI." }
Add-Type -AssemblyName System.Speech
$voice=New-Object System.Speech.Synthesis.SpeechSynthesizer
try {
  $fmt=[System.Speech.AudioFormat.SpeechAudioFormatInfo]::new(16000,[System.Speech.AudioFormat.AudioBitsPerSample]::Sixteen,[System.Speech.AudioFormat.AudioChannel]::Mono)
  $voice.SetOutputToWaveFile([IO.Path]::GetFullPath("speech.wav"),$fmt)
  $voice.Speak('Please check the weather forecast for tomorrow morning.')
} finally { $voice.Dispose() }
