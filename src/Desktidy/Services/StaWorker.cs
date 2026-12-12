using System.Collections.Concurrent;

namespace Desktidy.Services;

/// <summary>
/// 一條背景 STA 執行緒，依序執行工作。掃描桌面、解析捷徑、載入圖示都在這裡做，
/// 捷徑指向離線網路磁碟時只會讓這條執行緒等待，群組視窗與系統匣不會卡住。
/// （Shell 的 COM 物件在 STA 上最穩定，所以不用一般的執行緒集區。）
/// </summary>
public sealed class StaWorker : IDisposable
{
    private readonly BlockingCollection<Action> _queue = new();

    public StaWorker(string name)
    {
        var t = new Thread(Loop) { IsBackground = true, Name = name };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
    }

    private void Loop()
    {
        foreach (var work in _queue.GetConsumingEnumerable())
        {
            try { work(); }
            catch (Exception ex) { Log.Error("背景工作失敗", ex); }
        }
    }

    public Task<T> Run<T>(Func<T> func)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _queue.Add(() =>
        {
            try { tcs.SetResult(func()); }
            catch (Exception ex) { tcs.SetException(ex); }
        });
        return tcs.Task;
    }

    public void Dispose() => _queue.CompleteAdding();
}
