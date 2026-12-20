using StardustUtils;
using System.Collections.Concurrent;

namespace Campofinale.Database
{
    /// <summary>
    /// 每玩家独立的数据库写队列。
    /// 保证同一玩家的写操作严格串行（避免 MongoDB 同一文档并发覆盖 / 顺序错乱），
    /// 不同玩家之间由线程池并行调度。写操作在后台执行，不阻塞游戏主循环与接收线程。
    /// </summary>
    public sealed class PlayerDbWriteQueue : IDisposable
    {
        private readonly ConcurrentQueue<Func<Task>> _pending = new();
        private readonly SemaphoreSlim _signal = new(0);
        private readonly CancellationTokenSource _cts = new();
        private readonly Task _worker;
        private int _disposed;

        public PlayerDbWriteQueue()
        {
            _worker = Task.Run(ProcessLoop);
        }

        /// <summary>入队一个异步写操作，立即返回。队列已释放时退化为同步执行，确保最终一次保存不丢失。</summary>
        public void Enqueue(Func<Task> write)
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                try { write().GetAwaiter().GetResult(); }
                catch (Exception e) { Logger.PrintError($"PlayerDbWriteQueue sync write failed: {e.Message}"); }
                return;
            }

            _pending.Enqueue(write);
            _signal.Release();
        }

        /// <summary>等待当前已入队的写操作全部完成（供断开连接 / 关服前使用）。</summary>
        public void Drain(TimeSpan? timeout = null)
        {
            var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            // 绕过 Enqueue 的 disposed 检查：Dispose 流程中 disposed 可能已置位，需直接入队哨兵
            _pending.Enqueue(() => { tcs.TrySetResult(); return Task.CompletedTask; });
            _signal.Release();
            try { tcs.Task.Wait(timeout ?? TimeSpan.FromSeconds(30)); }
            catch { /* 超时或取消：尽力而为 */ }
        }

        private async Task ProcessLoop()
        {
            try
            {
                while (!_cts.IsCancellationRequested)
                {
                    await _signal.WaitAsync(_cts.Token).ConfigureAwait(false);
                    while (_pending.TryDequeue(out var write))
                    {
                        try
                        {
                            await write().ConfigureAwait(false);
                        }
                        catch (Exception e)
                        {
                            Logger.PrintError($"PlayerDbWriteQueue async write failed: {e.Message}");
                        }
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // 正常关闭路径
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;

            Drain();

            _cts.Cancel();
            try { _signal.Release(); } catch { /* 忽略 */ }
            try { _worker.Wait(TimeSpan.FromSeconds(5)); } catch { /* 忽略 */ }

            _cts.Dispose();
            _signal.Dispose();
        }
    }
}
