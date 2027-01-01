using System.Text;
using System.Threading.Channels;

namespace Host2VMRelay;

/// <summary>Keep the live window bounded. The disk writer is independent of display and filtering.</summary>
internal sealed class LogJournal : IDisposable
{
    internal const int Limit = 1000;
    private readonly object gate = new();
    private readonly Queue<string> recent = new();
    private readonly Channel<Write> queue = Channel.CreateBounded<Write>(new BoundedChannelOptions(16384)
        { SingleReader = true, AllowSynchronousContinuations = false });
    private sealed record Write(string File, string Line, TaskCompletionSource? Flush = null);
    private readonly Task worker;
    private bool closed;
    private int revision;
    private volatile string? error;
    internal string? Error => error;
    internal int Revision => Volatile.Read(ref revision);
    internal static string Folder => Path.Combine(Settings.Folder, "logs");
    internal static string FileFor(DateTime timestamp) => Path.Combine(Folder, timestamp.ToString("yyyy-MM-dd",
        System.Globalization.CultureInfo.InvariantCulture) + ".log");

    public LogJournal() => worker = Task.Run(WriteLoop);
    internal void Add(string message, DateTime? timestamp = null)
    {
        lock (gate)
        {
            if (closed) return;
            var now = timestamp ?? DateTime.Now;
            string line = now.ToString("HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture)
                + "  " + message.ReplaceLineEndings("  ");
            if (recent.Count == Limit) recent.Dequeue();
            recent.Enqueue(line.Length > 4096 ? line[..4096] + "…" : line);
            Interlocked.Increment(ref revision);
            if (!queue.Writer.TryWrite(new Write(FileFor(now), line)))
                error = "归档队列已满，部分日志未写入文件。";
        }
    }
    internal string[] Snapshot() { lock (gate) return recent.ToArray(); }
    internal void Clear()
    {
        lock (gate) { recent.Clear(); Interlocked.Increment(ref revision); }
    }
    internal async Task FlushAsync()
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await queue.Writer.WriteAsync(new Write("", "", completion));
        await completion.Task;
    }
    private async Task WriteLoop()
    {
        var buffer = new StringBuilder();
        while (await queue.Reader.WaitToReadAsync().ConfigureAwait(false))
        {
            if (!queue.Reader.TryRead(out var first)) continue;
            if (first.Flush is not null) { first.Flush.TrySetResult(); continue; }
            buffer.Clear().AppendLine(first.Line);
            while (buffer.Length < 65536 && queue.Reader.TryPeek(out var next) && next.File == first.File
                && queue.Reader.TryRead(out var item))
                buffer.AppendLine(item.Line);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(first.File)!);
                await File.AppendAllTextAsync(first.File, buffer.ToString(), Encoding.UTF8).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                error = "部分日志归档失败，请检查目录权限及可用空间。" + ex.Message;
            }
        }
    }
    public void Dispose()
    {
        lock (gate)
        {
            if (closed) return;
            closed = true;
            queue.Writer.TryComplete();
        }
        worker.GetAwaiter().GetResult();
    }
}
