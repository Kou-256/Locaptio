using System.Text.Json;

namespace Locaptio.WinUI;

// 送信用の JSON、キー、検索した資料本文は履歴に含めない。
internal sealed record AssistHistoryItem(string Question, string Answer, string Time, string Status, bool Pinned);

internal sealed class AssistHistory(string path)
{
    internal const int Capacity = 80;
    public AssistHistoryItem[] Load() => File.Exists(path)
        ? JsonSerializer.Deserialize<AssistHistoryItem[]>(File.ReadAllBytes(path)) ?? []
        : [];

    public void Save(IEnumerable<AssistHistoryItem> items)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // 書込み中に終了しても直前の確定済みファイルを残す。
        var tmp = path + ".tmp";
        using (var stream = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, items.Take(Capacity).ToArray());
            stream.Flush(true);
        }
        File.Move(tmp, path, true);
    }
}
