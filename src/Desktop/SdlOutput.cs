using System.Diagnostics;
using Silk.NET.SDL;
using TVS.Application;

namespace TVS.Desktop;

public sealed class SdlOutput : IAudioOutput
{
    public string? Driver { get; private set; }

    public Task WriteAsync(float[] samples, int rate, int channels, CancellationToken cancellation) =>
        Task.Run(() => Write(samples, rate, channels, cancellation), cancellation);

    private unsafe void Write(float[] samples, int rate, int channels, CancellationToken token)
    {
        bool started = false;
        try
        {
            using var sdl = Sdl.GetApi();
            if (sdl.InitSubSystem(Sdl.InitAudio) != 0) throw new AudioDeviceException(sdl.GetErrorS(), beforeOutput: true);
            uint device = 0;
            try
            {
                Driver = sdl.GetCurrentAudioDriverS();
                var wanted = new AudioSpec
                {
                    Freq = rate, Channels = (byte)channels, Format = Sdl.AudioF32Sys, Samples = 512
                };
                AudioSpec actual;
                device = sdl.OpenAudioDevice((byte*)null, 0, &wanted, &actual, 0);
                if (device == 0) throw new AudioDeviceException(sdl.GetErrorS(), beforeOutput: true);
                token.ThrowIfCancellationRequested();
                fixed (float* data = samples)
                    if (sdl.QueueAudio(device, data, checked((uint)samples.Length * sizeof(float))) != 0)
                        throw new AudioDeviceException(sdl.GetErrorS(), beforeOutput: true);

                started = true;
                sdl.PauseAudioDevice(device, 0);
                var timer = Stopwatch.StartNew();
                double timeout = (double)samples.Length / channels / rate + 3;
                while (sdl.GetQueuedAudioSize(device) > 0)
                {
                    if (sdl.GetAudioDeviceStatus(device) != AudioStatus.Playing ||
                        timer.Elapsed.TotalSeconds > timeout)
                        throw new AudioDeviceException("Audio device stopped responding.");
                    if (token.WaitHandle.WaitOne(10)) token.ThrowIfCancellationRequested();
                }
                // The device still owns the final buffer when the SDL queue empties.
                if (token.WaitHandle.WaitOne(1 + 2000 * actual.Samples / rate)) token.ThrowIfCancellationRequested();
                if (sdl.GetAudioDeviceStatus(device) != AudioStatus.Playing)
                    throw new AudioDeviceException("Audio device disconnected.");
            }
            finally
            {
                if (device != 0) sdl.CloseAudioDevice(device);
                sdl.QuitSubSystem(Sdl.InitAudio);
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            throw new AudioDeviceException("SDL unavailable.", ex, beforeOutput: !started);
        }
    }
}
