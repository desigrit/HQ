$ErrorActionPreference = "Stop"
if ($env:GITHUB_ACTIONS -ne 'true') { throw "Run the background audio check on an isolated Windows runner." }
# Scope the audio device substitution to a disposable copy. Never package it.
$test = (New-Item -ItemType Directory -Path "artifacts/audio-check").FullName
Copy-Item -Path "artifacts/win-x64/*" -Destination $test -Recurse
$server = Join-Path $test "backend/server"
Copy-Item "$server/capture_worker.py" "$server/original_worker.py"
Copy-Item tests/endpoint_capture.py "$server/capture_worker.py" -Force
$folder = (New-Item -ItemType Directory -Path "caption-check").FullName
Add-Type -AssemblyName System.Speech
$voice = New-Object System.Speech.Synthesis.SpeechSynthesizer
try {
    $format = [System.Speech.AudioFormat.SpeechAudioFormatInfo]::new(16000, 'Sixteen', 'Mono')
    $phrases = @(
        'Please check the weather forecast for tomorrow morning before we leave the house.',
        'The first train to London leaves from platform seven just after breakfast.',
        'When we reach the station we will meet our friends outside the coffee shop.',
        'There is a beautiful garden with a little fountain on the other side of the river.',
        'We should bring enough sandwiches and water for everyone to enjoy a picnic.',
        'Please remember to bring the purple umbrella in case it starts raining again.'
    )
    for ($i = 0; $i -lt $phrases.Count; $i++) {
        $voice.SetOutputToWaveFile("$test/backend/phrase-$i.wav", $format)
        $voice.Speak($phrases[$i])
        $voice.SetOutputToNull()
    }
} finally { $voice.Dispose() }

# A separate process owns the foreground for the duration of capture.
Add-Type -AssemblyName System.Windows.Forms
$form = New-Object System.Windows.Forms.Form
$form.Text = "Foreground test window"
$form.Width = 250
$form.Height = 100
$form.TopMost = $true
$env:HQ_TEST_FOREGROUND = $form.Handle.ToInt64().ToString()
$app = Start-Process -FilePath "$test/HQ.exe" -ArgumentList '--smoke','--background-speech' -WorkingDirectory $folder -PassThru -WindowStyle Hidden
try {
    $watch = [Diagnostics.Stopwatch]::StartNew()
    while (!$app.HasExited) {
        if (!$form.Visible -and (Test-Path "$folder/ready.txt")) { $form.Show(); $form.Activate() }
        [Windows.Forms.Application]::DoEvents()
        if ($watch.Elapsed.TotalSeconds -gt 240) { $app.Kill(); throw 'Background captions timed out.' }
        Start-Sleep -Milliseconds 80
    }
    if (Test-Path "$folder/crash.txt") { Get-Content "$folder/crash.txt" }
    if ($app.ExitCode -ne 0 -or !(Test-Path "$folder/background.ok")) { throw 'Background captions failed.' }
    Get-Content "$folder/background.ok"
} finally { $form.Dispose() }
