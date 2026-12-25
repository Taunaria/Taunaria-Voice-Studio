using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using TVS.Application;

namespace TVS.Desktop;

internal sealed partial class SystemSpeech : ILocalSpeech
{
    private readonly SemaphoreSlim playback = new(1, 1);

    public async Task<bool> SpeakAsync(string language, string[] phrases, int tempoPercent, int pauseMilliseconds,
        CancellationToken cancellation)
    {
        await playback.WaitAsync(cancellation);
        try
        {
            if (OperatingSystem.IsMacOS())
                return await SpeakMacAsync(language, phrases, tempoPercent, pauseMilliseconds, cancellation);
            if (OperatingSystem.IsWindows())
                return await SpeakWindowsAsync(language, phrases, tempoPercent, pauseMilliseconds, cancellation);
            return false;
        }
        catch (Win32Exception ex) { throw new IOException("System speech unavailable.", ex); }
        finally { playback.Release(); }
    }

    private static async Task<bool> SpeakMacAsync(string language, string[] phrases, int tempoPercent,
        int pauseMilliseconds, CancellationToken cancellation)
    {
        // The macOS speech manager recognizes inline commands. This preview accepts literal text only.
        if (phrases.Any(phrase => phrase.Contains("[[", StringComparison.Ordinal)))
            throw new InvalidDataException("Inline speech commands are not supported.");
        var catalog = await RunAsync("/usr/bin/say", ["-v", "?"], null, cancellation);
        if (catalog.Code != 0) throw new IOException("Voice list unavailable.");
        var matching = catalog.Output.Split('\n').Select(line => VoiceLine().Match(line))
            .Where(match => match.Success)
            .Select(match => (Name: match.Groups[1].Value, Tag: match.Groups[2].Value.Replace('_', '-')))
            .FirstOrDefault(voice => Matches(language, voice.Tag));
        if (matching.Name is null) return false;

        string rate = (tempoPercent * 175 / 100).ToString(CultureInfo.InvariantCulture);
        for (int i = 0; i < phrases.Length; i++)
        {
            if (i > 0) await Task.Delay(pauseMilliseconds, cancellation);
            if (string.IsNullOrWhiteSpace(phrases[i])) continue;
            var spoken = await RunAsync("/usr/bin/say", ["-v", matching.Name, "-r", rate, "-f", "-"], phrases[i], cancellation);
            if (spoken.Code != 0) throw new IOException("Could not start offline speech.");
        }
        return true;
    }

    private static bool Matches(string requested, string installed) =>
        string.Equals(installed, requested, StringComparison.OrdinalIgnoreCase) ||
        (!requested.Contains('-') && installed.StartsWith(requested + "-", StringComparison.OrdinalIgnoreCase));

    private static async Task<bool> SpeakWindowsAsync(string language, string[] phrases, int tempoPercent,
        int pauseMilliseconds, CancellationToken cancellation)
    {
        // The script is fixed. Dialog text travels only as JSON on standard input.
        string executable = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
        var data = JsonSerializer.Serialize(new
        {
            Language = language, Phrases = phrases, Rate = (tempoPercent - 100) / 10, Pause = pauseMilliseconds
        });
        var result = await RunAsync(executable,
            ["-NoLogo", "-NoProfile", "-NonInteractive", "-EncodedCommand", WindowsCommand], data, cancellation);
        if (result.Code == 3) return false;
        if (result.Code != 0) throw new IOException("Could not start offline speech.");
        return true;
    }

    private static readonly string WindowsCommand = Convert.ToBase64String(Encoding.Unicode.GetBytes("""
        $ErrorActionPreference = 'Stop'
        $draft = [Console]::In.ReadToEnd() | ConvertFrom-Json
        Add-Type -AssemblyName System.Speech
        $speech = New-Object System.Speech.Synthesis.SpeechSynthesizer
        try {
            $voice = $speech.GetInstalledVoices() | Where-Object {
                $_.Enabled -and ($_.VoiceInfo.Culture.Name -eq $draft.Language -or
                (-not $draft.Language.Contains('-') -and $_.VoiceInfo.Culture.TwoLetterISOLanguageName -eq $draft.Language))
            } | Select-Object -First 1
            if ($null -eq $voice) { exit 3 }
            $speech.SelectVoice($voice.VoiceInfo.Name)
            $speech.Rate = $draft.Rate
            $speech.SetOutputToDefaultAudioDevice()
            for ($i = 0; $i -lt $draft.Phrases.Count; $i++) {
                if ($i -gt 0) { Start-Sleep -Milliseconds $draft.Pause }
                if (-not [string]::IsNullOrWhiteSpace($draft.Phrases[$i])) { $speech.Speak([string]$draft.Phrases[$i]) }
            }
        } finally { $speech.Dispose() }
        """));

    private static async Task<(int Code, string Output)> RunAsync(string executable, string[] arguments,
        string? input, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        var info = new ProcessStartInfo(executable)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false)
        };
        foreach (var argument in arguments) info.ArgumentList.Add(argument);
        using var process = Process.Start(info) ?? throw new IOException("Unable to start system speech.");
        using var stop = cancellation.Register(() =>
        {
            try { process.Kill(entireProcessTree: true); }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception) { }
        });
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        try
        {
            if (input is not null) await process.StandardInput.WriteAsync(input.AsMemory(), cancellation);
            process.StandardInput.Close();
            await process.WaitForExitAsync(cancellation);
        }
        finally
        {
            if (!process.HasExited) await process.WaitForExitAsync();
            await Task.WhenAll(output, error);
        }
        return (process.ExitCode, await output);
    }

    [GeneratedRegex(@"^(.+?)\s+([A-Za-z]{2,8}[_-][A-Za-z0-9_-]+)\s+#")]
    private static partial Regex VoiceLine();
}
