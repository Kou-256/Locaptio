using System.Diagnostics;
using Locaptio.Core;
using Microsoft.UI.Xaml;

namespace Locaptio.WinUI;

/// <summary>
/// A recording that was being written when Locaptio ended abruptly. The session snapshot only exists when there is
/// text, so each recording leaves its own marker (its path, next to the snapshots) until its file is finished. At the
/// next start a marker whose process is gone is repaired and offered, or – when it ended before anything was recorded –
/// its empty file is removed and the user is told.
/// </summary>
public sealed partial class MainWindow
{
    private string RecordingMarkerPath => Path.Combine(Path.GetDirectoryName(autosavePath)!, $"recording-{Environment.ProcessId}.txt");
    private string interruptedRecordingToOpen = "";

    private void MarkRecordingInProgress(string path)
    {
        if (autosavePath.Length == 0) return;
        try { Directory.CreateDirectory(Path.GetDirectoryName(RecordingMarkerPath)!); File.WriteAllText(RecordingMarkerPath, path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private void ClearRecordingInProgress()
    {
        if (autosavePath.Length == 0) return;
        try { File.Delete(RecordingMarkerPath); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Repairs recordings whose process is gone, except the one the session snapshot will restore.</summary>
    private void FindInterruptedRecordings(string folder, HashSet<int> running, string? sessionRecording)
    {
        var markers = Directory.EnumerateFiles(folder, "recording-*.txt")
            .Where(file => !int.TryParse(Path.GetFileNameWithoutExtension(file)["recording-".Length..], out int id) || !running.Contains(id))
            .OrderByDescending(File.GetLastWriteTimeUtc).ToList();
        if (markers.Count == 0) return;
        var found = new List<(string Marker, string? Path)>();
        foreach (string marker in markers)
        {
            try { string path = File.ReadAllText(marker).Trim(); found.Add((marker, path.Length > 0 && !string.Equals(path, sessionRecording, StringComparison.OrdinalIgnoreCase) ? path : null)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        _ = RecoverInterruptedRecordingsAsync(found);
    }

    private async Task RecoverInterruptedRecordingsAsync(List<(string Marker, string? Path)> found)
    {
        var recovered = new List<string>(); var empty = new List<string>();
        await Task.Run(() =>
        {
            foreach (var (marker, path) in found)
            {
                if (path is not null)
                    try
                    {
                        // A recording whose target was switched is in numbered parts until it stops.
                        var files = new[] { path }.Concat(Enumerable.Range(1, 50).Select(n => VideoPartPath(path, n)).TakeWhile(File.Exists)).Where(File.Exists).ToList();
                        foreach (string file in files.Count > 0 ? files : [path])
                        {
                            if (SessionAutosave.RecoverRecording(file) is { } usable) recovered.Add(usable);
                            else if (RemoveEmptyRecording(file)) empty.Add(file);
                        }
                    }
                    // The video worker outlives the window and may still be finishing the file: try again at the next start.
                    catch (TimeoutException) { continue; }
                try { File.Delete(marker); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        });
        if (closing || recovered.Count + empty.Count == 0) return;
        if (recovered.Count > 0)
        {
            interruptedRecordingToOpen = recovered[0];
            InterruptedRecordingNotice.Severity = Microsoft.UI.Xaml.Controls.InfoBarSeverity.Success;
            InterruptedRecordingNotice.Title = "中断された録画・録音を復元しました";
            InterruptedRecordingNotice.Message = "アプリが正常に終了しなかったため、最後に書き込まれた位置までを再生できる状態に直しました: "
                + string.Join("、", recovered.Select(Path.GetFileName)) + (empty.Count > 0 ? $"（ほかに、録り始める前に終了した {empty.Count} 件の空のファイルを削除しました）" : "");
            OpenInterruptedButton.Visibility = Visibility.Visible;
        }
        else
        {
            InterruptedRecordingNotice.Severity = Microsoft.UI.Xaml.Controls.InfoBarSeverity.Informational;
            InterruptedRecordingNotice.Title = "中断された録画・録音には、復元できる内容がありませんでした";
            InterruptedRecordingNotice.Message = "録画・録音が実際に始まる前（「● 録画の準備中…」の間など）にアプリが終了したため、何も記録されていませんでした。空のファイルは削除しました: "
                + string.Join("、", empty.Select(Path.GetFileName));
            OpenInterruptedButton.Visibility = Visibility.Collapsed;
        }
        InterruptedRecordingNotice.IsOpen = true;
    }

    /// <summary>Deletes a recording file that holds nothing (and its empty search data and folder). False when it is not empty.</summary>
    private static bool RemoveEmptyRecording(string path)
    {
        try
        {
            var info = new FileInfo(path); bool existed = info.Exists;
            if (existed && info.Length > 0) return false;
            if (existed) info.Delete();
            string sidecar = RecordingTranscript.Sidecar(path);
            if (File.Exists(sidecar) && RecordingTranscript.LoadAsync(path).GetAwaiter().GetResult() is not { Phrases.Length: > 0 }) File.Delete(sidecar);
            string? folder = Path.GetDirectoryName(path);
            if (folder is not null && Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
            return existed;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { return false; }
    }

    private async void OpenInterruptedRecordingClick(object sender, RoutedEventArgs e)
    {
        if (interruptedRecordingToOpen.Length == 0 || !File.Exists(interruptedRecordingToOpen)) return;
        if (!await ConfirmTranscriptReplacementAsync("中断された録画・録音を開きます。")) return;
        InterruptedRecordingNotice.IsOpen = false;
        await LoadRecordingAsync(interruptedRecordingToOpen);
        restoredInterruptedPath = interruptedRecordingToOpen;
    }
}
