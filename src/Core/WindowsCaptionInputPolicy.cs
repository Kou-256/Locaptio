using Locaptio.Core.Audio;

namespace Locaptio.Core;
public static class WindowsCaptionInputPolicy
{
    // Windows controls its own default endpoints; microphone inclusion is its own toggle.
    public static bool Supported(AudioInputSelection input) => input.Kind == "system" && input.DeviceId.Length == 0
        || input.Kind == "mixed" && input.DeviceId.Length == 0;
    public static AudioInputSelection Normalize(AudioInputSelection input) => input.Kind is "mixed" or "microphone" ? new("mixed") : new();
    public static List<AudioInputChoice> Choices() => [new("PC内音声（既定の出力）", new()), new("PC内音声＋マイク（Windowsの既定の機器）", new("mixed"))];

    /// <summary>Selection kind of an entry that makes a connected playback device Windows' default output.</summary>
    public const string SwitchOutput = "switch-output";

    /// <summary>
    /// The choices plus every connected playback device. Live Captions only hears the default output, so choosing a
    /// device makes it the default (it is not stored as the input); the first entry names the current default.
    /// </summary>
    public static List<AudioInputChoice> Choices(IReadOnlyList<Locaptio.Core.Audio.OutputLevel> outputs)
    {
        var standard = outputs.FirstOrDefault(o => o.IsDefault);
        var result = Choices();
        if (standard is not null) result[0] = new("PC内音声（既定の出力: " + standard.Name + "）", new());
        foreach (var output in outputs.Where(o => !o.IsDefault))
            result.Add(new("出力を切り替え: " + output.Name, new(SwitchOutput, output.Id)));
        return result;
    }
}
