using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Locaptio.Core;
using ScreenRecorderLib;

namespace Locaptio.WinUI;

// Media Foundation can buffer the entire first few seconds. Keep the encoder alive
// independently of the UI until it has drained those frames and finalized the MP4.
internal sealed class VideoWorker
{
    private sealed record Request(int Parent, CaptureChoice Choice, string Path, bool Hardware, RecorderApi? Api, string? TestPattern);
    private sealed class HandleConverter : JsonConverter<nint>
    {
        public override nint Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => (nint)reader.GetInt64();
        public override void Write(Utf8JsonWriter writer, nint value, JsonSerializerOptions options) => writer.WriteNumberValue(value);
    }
    private static readonly JsonSerializerOptions Json = new() { Converters = { new HandleConverter() } };
    private readonly Process process;
    private readonly BinaryWriter input;
    private readonly TaskCompletionSource<long> started = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private TaskCompletionSource<bool>? reply;
    public Task<long> Started => started.Task;
    public Task<string?> Completed { get; }

    private static string? TestPattern()
    {
        var args = Environment.GetCommandLineArgs();
        return args.Contains("--verify-video") && args.Contains("--with-assist") && args.Contains("--pattern-probe")
            ? Path.Combine(Path.GetTempPath(), "Locaptio-test-pattern.mp4") : null;
    }

    public VideoWorker(CaptureChoice choice, string path, bool hardware, RecorderApi? api,
        Action<byte[], int, int> preview, Action<string> warning)
    {
        string request = JsonSerializer.Serialize(new Request(Environment.ProcessId, choice, path, hardware, api, TestPattern()), Json);
        process = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--video-worker")
        {
            UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden,
            RedirectStandardInput = true, RedirectStandardOutput = true,
            StandardInputEncoding = new System.Text.UTF8Encoding(false)
        }) ?? throw new IOException("録画プロセスを起動できません。");
        input = new BinaryWriter(process.StandardInput.BaseStream);
        Completed = Task.Run(() =>
        {
            try
            {
                Send(request);
                using var reader = new BinaryReader(process.StandardOutput.BaseStream);
                while (true)
                {
                    switch (reader.ReadString())
                    {
                        case "started": started.TrySetResult(reader.ReadInt64()); break;
                        case "warning": warning(reader.ReadString()); break;
                        case "reply": reply?.TrySetResult(reader.ReadBoolean()); break;
                        case "preview":
                            int w = reader.ReadInt32(), h = reader.ReadInt32();
                            var pixels = new byte[checked(w * h * 4)];
                            reader.BaseStream.ReadExactly(pixels);
                            preview(pixels, w, h);
                            break;
                        case "done": return (string?)null;
                        case "error": return reader.ReadString();
                        default: throw new InvalidDataException("録画プロセスの応答が不正です。");
                    }
                }
            }
            catch (Exception ex) { return "録画プロセスとの通信が切れました: " + ex.Message; }
            finally { reply?.TrySetResult(false); }
        });
    }

    private void Send(string command)
    {
        lock (input) { input.Write(command); input.Flush(); }
    }
    private void SendControl(string command)
    {
        // The recorder may already have failed and closed its pipe. The recording
        // loop observes Completed and reports that failure on the UI thread.
        try { Send(command); }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException) { }
    }
    public void Pause() => SendControl("pause");
    public void Resume() => SendControl("resume");
    private bool Confirm(string command)
    {
        lock (input)
        {
            reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Send(command);
            return reply.Task.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
        }
    }
    public bool TakeSnapshot(string path) => Confirm("snapshot " + path);
    public void SetRegion(CaptureRegion region)
    {
        if (!Confirm("region " + JsonSerializer.Serialize(region))) throw new IOException("範囲を変更できません。");
    }

    public async Task<string?> StopAsync()
    {
        try
        {
            SendControl("stop");
            return await Completed.WaitAsync(TimeSpan.FromMinutes(2));
        }
        finally
        {
            try { input.Dispose(); } catch (IOException) { }
            try { await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5)); }
            catch (TimeoutException) { process.Kill(); }
            finally { process.Dispose(); }
        }
    }

    public static async Task<int> RunAsync()
    {
        using var reader = new BinaryReader(Console.OpenStandardInput());
        var output = new BinaryWriter(Console.OpenStandardOutput());
        void Emit(string kind, Action<BinaryWriter>? payload = null)
        {
            lock (output)
            {
                try { output.Write(kind); payload?.Invoke(output); output.Flush(); }
                catch (IOException) { } // Parent exited. Never let a broken pipe interrupt finalization.
            }
        }
        try
        {
            var request = JsonSerializer.Deserialize<Request>(reader.ReadString(), Json)!;
            using var parent = Process.GetProcessById(request.Parent);
            var exited = parent.WaitForExitAsync();
            using var writing = new EventWaitHandle(false, EventResetMode.ManualReset, SessionAutosave.VideoWriterName(request.Path));
            RecordingSourceBase source = request.TestPattern is { } pattern
                ? new VideoRecordingSource(pattern) { IsVideoFramePreviewEnabled = true, VideoFramePreviewSize = new ScreenSize(320, 0) }
                : MainWindow.CreateVideoSource(request.Choice, request.Api);
            long lastPreviewFrame = 0;
            int pending = 0;
            source.OnFrameRecorded += (_, e) =>
            {
                var frame = e.BitmapData;
                long now = Stopwatch.GetTimestamp();
                if (frame.Width <= 0 || frame.Height <= 0 || Stopwatch.GetElapsedTime(Interlocked.Read(ref lastPreviewFrame), now).TotalMilliseconds < 250 ||
                    Interlocked.Exchange(ref pending, 1) != 0) return;
                Interlocked.Exchange(ref lastPreviewFrame, now);
                int width = frame.Width, height = frame.Height, stride = frame.Stride;
                var pixels = new byte[width * height * 4];
                for (int row = 0; row < height; row++) Marshal.Copy(frame.Data + row * stride, pixels, row * width * 4, width * 4);
                for (int i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
                _ = Task.Run(() =>
                {
                    try { Emit("preview", w => { w.Write(width); w.Write(height); w.Write(pixels); }); }
                    finally { Interlocked.Exchange(ref pending, 0); }
                });
            };
            var options = MainWindow.VideoOptions(request.Choice, source, message => Emit("warning", w => w.Write(message)));
            options.VideoEncoderOptions.IsHardwareEncodingEnabled = options.VideoEncoderOptions.IsFixedFramerate = request.Hardware;
            var completed = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
            // The library writes into this stream, unbuffered: each fragment reaches Windows as soon as it is made, so even
            // this process ending abruptly (power loss, killed) keeps everything recorded so far. Given a path, Media
            // Foundation buffers the file itself and a crash in the first seconds left an empty MP4.
            using (var file = new FileStream(request.Path, FileMode.Create, FileAccess.ReadWrite, FileShare.Read, bufferSize: 0))
            using (var recorder = Recorder.CreateRecorder(options))
            {
                recorder.OnStatusChanged += (_, e) =>
                {
                    if (e.Status == RecorderStatus.Recording) Emit("started", w => w.Write(Stopwatch.GetTimestamp()));
                };
                recorder.OnRecordingComplete += (_, _) => completed.TrySetResult(null);
                recorder.OnRecordingFailed += (_, e) => completed.TrySetResult(string.IsNullOrWhiteSpace(e.Error) ? "不明なエラー" : e.Error);
                recorder.Record(file);
                try
                {
                    while (!exited.IsCompleted && !completed.Task.IsCompleted)
                    {
                        var read = Task.Run(reader.ReadString);
                        if (await Task.WhenAny(exited, completed.Task, read) != read) break;
                        string command = await read;
                        if (command == "stop") break;
                        if (command == "pause") recorder.Pause();
                        else if (command == "resume") recorder.Resume();
                        else
                        {
                            bool ok = false;
                            try
                            {
                                if (command.StartsWith("snapshot ")) ok = recorder.TakeSnapshot(command[9..]);
                                else if (command.StartsWith("region ") && source is DisplayRecordingSource display)
                                {
                                    var r = JsonSerializer.Deserialize<CaptureRegion>(command[7..]);
                                    display.SourceRect = new ScreenRect(r.X, r.Y, r.Width, r.Height);
                                    recorder.GetDynamicOptionsBuilder().SetUpdatedRecordingSource(display).Apply();
                                    ok = true;
                                }
                            }
                            catch (Exception) { }
                            Emit("reply", w => w.Write(ok));
                        }
                    }
                }
                catch (IOException) { } // EOF on forced termination.
                finally
                {
                    if (!completed.Task.IsCompleted) recorder.Stop();
                    if (await completed.Task.WaitAsync(TimeSpan.FromMinutes(2)) is { } error) throw new IOException(error);
                }
            }
            // Windows' editing components take the index's last keyframe as the end (Mp4Repair.HasSeekIndex).
            MainWindow.DropSeekIndex(request.Path);
            writing.Set();
            Emit("done");
            return 0;
        }
        catch (Exception ex) { Emit("error", w => w.Write(ex.Message)); return 1; }
    }
}
