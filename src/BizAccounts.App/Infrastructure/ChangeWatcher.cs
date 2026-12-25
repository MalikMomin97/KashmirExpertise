using System.IO;
using System.Windows.Threading;

namespace BizAccounts.App.Infrastructure;

/// <summary>Notices when the books change outside this window (e.g. an AI agent adding entries through the
/// KashmirExpertise MCP server) by checking the database files' size and time every couple of seconds.
/// It holds no connection or file handle, so restore and delete-all keep working.</summary>
public sealed class ChangeWatcher
{
    private readonly string _db;
    private readonly DispatcherTimer _timer;
    private (long, DateTime, long, DateTime) _last;

    public event Action? Changed;

    public ChangeWatcher(string dbPath, TimeSpan every)
    {
        _db = dbPath;
        _last = Stamp();
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = every };
        _timer.Tick += (_, _) => Check();
        _timer.Start();
    }

    private (long, DateTime, long, DateTime) Stamp()
    {
        static (long, DateTime) Of(string f)
        {
            var i = new FileInfo(f);
            return i.Exists ? (i.Length, i.LastWriteTimeUtc) : (0, default);
        }
        var (a, b) = Of(_db);
        var (c, d) = Of(_db + "-wal");
        return (a, b, c, d);
    }

    private void Check()
    {
        try
        {
            var now = Stamp();
            if (now == _last) return;
            _last = now;
            Changed?.Invoke();
        }
        catch (Exception ex) { Log.Error(ex); }
    }
}
