using System.Diagnostics;
using System.Text.Json;
using NAudio.Wave;

namespace Locaptio.WinUI;

public sealed partial class MainWindow
{
    private static readonly string SpokenFolder = Path.Combine(Path.GetTempPath(),"Locaptio-Spoken-QA");
    private static bool SpokenVerification => Environment.GetCommandLineArgs().Contains("--verify-spoken-qa") &&
        Environment.GetCommandLineArgs().Contains("--with-assist");
    private int spokenIndex;
    private AssistSet? spokenSet;
    private void SpokenLog(string kind, string text)
    {
        if (spokenSet == null) return;
        File.AppendAllText(Path.Combine(SpokenFolder, $"run-{Environment.ProcessId}.jsonl"),
            JsonSerializer.Serialize(new { at=DateTime.Now, index=spokenIndex, kind,text })+"\n");
    }
    private async Task VerifySpokenAsync()
    {
        try
        {
            spokenSet=JsonSerializer.Deserialize<AssistSet>(File.ReadAllText(Path.Combine(SpokenFolder,"set.json")))!;
            if (spokenSet.NeedsAI) throw new InvalidOperationException("Original Q&A required");
            settings.SpeechEngine="windows-live"; settings.AudioInputKind="system"; settings.CaptionMode="japanese";
            settings.AutosaveSession=false; settings.CorrectTranscriptWithAi=false; settings.SpeakerDiarization=false;
            ApplySettings();
            AssistClick(this, new Microsoft.UI.Xaml.RoutedEventArgs());
            await StartAsync();
            for(int i=0;i<500 && !windowsBridgeConnected && captionStop!=null;i++) await Task.Delay(100);
            if (!windowsBridgeConnected || assistWorker==null) throw new Exception(StatusText.Text);
            await Task.Delay(1200);
            var order=Environment.GetEnvironmentVariable("LOCAPTIO_SPOKEN_IDS")?.Split(',').Select(int.Parse) ?? Enumerable.Range(1,spokenSet.Items.Length);
            foreach (int i in order)
            {
                if(closing || captionStop==null || File.Exists(Path.Combine(SpokenFolder,"stop"))) break;
                spokenIndex=i;
                using var reader=new WaveFileReader(Path.Combine(SpokenFolder,i+".wav"));
                using var output=new WaveOutEvent();
                output.Init(reader);
                SpokenLog("start",reader.TotalTime.ToString());
                output.Play();
                while(output.PlaybackState==PlaybackState.Playing) await Task.Delay(50);
                SpokenLog("end","");
                await Task.Delay(2300);
            }
            await Task.Delay(2000);
            SpokenLog("done","");
        }
        catch(Exception ex){File.WriteAllText(Path.Combine(SpokenFolder,$"error-{Environment.ProcessId}.txt"),ex.ToString());Environment.ExitCode=1;}
        finally {await ShutdownAsync();}
    }
}
