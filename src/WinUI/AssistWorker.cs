using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Locaptio.Core;

namespace Locaptio.WinUI;

internal sealed record AssistEvent(long Id, int Revision, string English, bool Final, int SpeakerId,
    double SpeakerConfidence, string SourceLanguage, bool AiCorrected, bool SourceCorrected, string Time, bool Manual, bool Test, string Feedback = "", bool Inferred = false);
internal sealed record AssistUsage(int Requests, int Input, int Output, int Cached, double Cost, double Day, double Month, bool Estimated);
internal sealed record AssistResult(AssistEvent Event, string Text, string Model, string Status, string Preview, long Ms, long First, AssistUsage Usage, string Original = "", string Evidence = "");

internal sealed class AssistWorker(object config, Action<AssistResult> display, Action<string, bool> status) : IDisposable
{
    internal static readonly string Binary = Path.Combine(AppContext.BaseDirectory, "locaptio-assist.exe");
    private readonly CancellationTokenSource stop = new();
    private readonly Channel<AssistEvent> input = Channel.CreateBounded<AssistEvent>(
        new BoundedChannelOptions(16) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });
    public void Post(AssistEvent e) => input.Writer.TryWrite(e);
    public void Start() => _ = Task.Run(RunAsync);
    public void Dispose() { stop.Cancel(); input.Writer.TryComplete(); }

    private async Task RunAsync()
    {
        for (int attempt = 0; !stop.IsCancellationRequested; attempt++)
        {
            try { await ConnectAsync(stop.Token); }
            catch (Exception) when (!stop.IsCancellationRequested) { }
            catch (Exception) { return; }
            if (stop.IsCancellationRequested) return;
            if (attempt >= 2) { status("ワーカー停止。設定を再適用してください", true); return; }
            status("ワーカーを再起動します。履歴と利用量をリセットします", false);
            await Task.Delay(500);
        }
    }

    private async Task ConnectAsync(CancellationToken token)
    {
        using var process = Process.Start(new ProcessStartInfo(Binary)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
            RedirectStandardOutput = true, StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8
        })!;
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
        using var registration = lifetime.Token.Register(() => { try { process.Kill(); } catch { } });
        // パイプの読み書きは独立させ、遅い推論や切断で字幕スレッドを待たせない。
        async Task WriteAsync()
        {
            await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(config));
            await foreach (var e in input.Reader.ReadAllAsync(lifetime.Token))
                await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(e));
        }
        async Task ReadAsync()
        {
            while (await process.StandardOutput.ReadLineAsync(lifetime.Token) is string line)
                display(JsonSerializer.Deserialize<AssistResult>(line)!);
        }
        var read = ReadAsync();
        var write = WriteAsync();
        await Task.WhenAny(read, write);
        lifetime.Cancel();
        await Task.WhenAll(read, write);
    }
}
