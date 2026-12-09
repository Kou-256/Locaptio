using NAudio.CoreAudioApi;

namespace Locaptio.Core.Audio;

/// <summary>A playback device and how loud it is right now (peak meter, 0–1).</summary>
public sealed record OutputLevel(string Id, string Name, float Peak, bool IsDefault);

/// <summary>
/// Windows Live Captions (and PC audio without a chosen device) listen to Windows' default output only. When an app
/// plays to another device – Bluetooth headphones chosen in Zoom, for example – nothing is transcribed. This notices it.
/// Only peak meters are read: no audio is captured.
/// </summary>
public static class OutputRouting
{
    public const float Silent = .004f, Audible = .02f;

    /// <summary>The device sound is going to while the default output is silent, or null.</summary>
    public static OutputLevel? Misrouted(IReadOnlyList<OutputLevel> outputs)
    {
        var standard = outputs.FirstOrDefault(o => o.IsDefault);
        if (standard is null || standard.Peak >= Silent) return null;
        return outputs.Where(o => !o.IsDefault && o.Peak >= Audible).OrderByDescending(o => o.Peak).FirstOrDefault();
    }

    /// <summary>The active playback devices with their current peak; the default (multimedia) one is marked.</summary>
    public static IReadOnlyList<OutputLevel> Read()
    {
        using var devices = new MMDeviceEnumerator();
        string standard;
        try { using var output = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia); standard = output.ID; }
        catch (Exception) { return []; }
        var result = new List<OutputLevel>();
        foreach (var device in devices.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            using (device)
                try { result.Add(new(device.ID, device.FriendlyName, device.AudioMeterInformation.MasterPeakValue, device.ID == standard)); }
                catch (Exception) { }
        return result;
    }
}
