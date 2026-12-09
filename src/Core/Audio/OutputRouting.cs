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

/// <summary>
/// Makes a playback device Windows' default output (as "Set as default device" in Sound settings does), only when the
/// user asks for it. Uses the undocumented IPolicyConfig interface that Windows' own sound settings use.
/// </summary>
public static class DefaultOutput
{
    public static string? CurrentId()
    {
        try { using var devices = new MMDeviceEnumerator(); using var output = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia); return output.ID; }
        catch (Exception) { return null; }
    }

    /// <summary>Sets the default for apps and system sounds (Console and Multimedia); communications is left alone.</summary>
    public static void Set(string deviceId)
    {
        var config = (IPolicyConfig)new PolicyConfigClient();
        try
        {
            foreach (var role in new[] { Role.Console, Role.Multimedia })
                System.Runtime.InteropServices.Marshal.ThrowExceptionForHR(config.SetDefaultEndpoint(deviceId, role));
        }
        finally { System.Runtime.InteropServices.Marshal.ReleaseComObject(config); }
    }

    [System.Runtime.InteropServices.ComImport, System.Runtime.InteropServices.Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")]
    private class PolicyConfigClient { }

    [System.Runtime.InteropServices.ComImport, System.Runtime.InteropServices.Guid("f8679f50-850a-41cf-9c72-430f290290c8"),
     System.Runtime.InteropServices.InterfaceType(System.Runtime.InteropServices.ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        // Only SetDefaultEndpoint is called; the slots before it keep the vtable order.
        [System.Runtime.InteropServices.PreserveSig] int GetMixFormat(nint a, nint b);
        [System.Runtime.InteropServices.PreserveSig] int GetDeviceFormat(nint a, int b, nint c);
        [System.Runtime.InteropServices.PreserveSig] int ResetDeviceFormat(nint a);
        [System.Runtime.InteropServices.PreserveSig] int SetDeviceFormat(nint a, nint b, nint c);
        [System.Runtime.InteropServices.PreserveSig] int GetProcessingPeriod(nint a, int b, nint c, nint d);
        [System.Runtime.InteropServices.PreserveSig] int SetProcessingPeriod(nint a, nint b);
        [System.Runtime.InteropServices.PreserveSig] int GetShareMode(nint a, nint b);
        [System.Runtime.InteropServices.PreserveSig] int SetShareMode(nint a, nint b);
        [System.Runtime.InteropServices.PreserveSig] int GetPropertyValue(nint a, nint b, nint c);
        [System.Runtime.InteropServices.PreserveSig] int SetPropertyValue(nint a, nint b, nint c);
        [System.Runtime.InteropServices.PreserveSig] int SetDefaultEndpoint([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPWStr)] string deviceId, Role role);
    }
}
