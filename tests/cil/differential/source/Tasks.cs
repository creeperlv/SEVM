using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

/* Threads, tasks, async and await. Every output must be the same whatever the threads do. */
namespace TaskTests
{
    public static class Tasks
    {
        private static string Try(Action a)
        {
            try
            {
                a();
                return "ok";
            }
            catch (AggregateException e)
            {
                return "Aggregate[" + string.Join(",", e.InnerExceptions.Select(x => x.GetType_() + ":" + x.Message)) + "]";
            }
            catch (Exception e)
            {
                return e.GetType_() + ":" + e.Message;
            }
        }

        /* There is no reflection. */
        private static string GetType_(this Exception e) =>
            e is TaskCanceledException ? "TaskCanceled" : e is OperationCanceledException ? "OperationCanceled" : e is InvalidOperationException ? "InvalidOperation"
            : e is ArgumentException ? "Argument" : e is AggregateException ? "Aggregate" : e is SemaphoreFullException ? "SemaphoreFull" : "Exception";

        /* ---- Threads and what they wait for ---- */

        private static void Threads()
        {
            int sum = 0;
            var threads = new Thread[8];
            for (int i = 0; i < threads.Length; i++)
            {
                threads[i] = new Thread(o =>
                {
                    for (int k = 0; k < 1000; k++)
                        Interlocked.Add(ref sum, (int)o);
                });
                threads[i].Start(i);
            }
            foreach (Thread t in threads)
                t.Join();
            Show.Line("threads", sum + " " + threads[0].IsAlive + " " + Try(() => threads[0].Start(1)) + " " + Try(() => new Thread(() => { }).Start(1)));
            var named = new Thread(() => { sum = Thread.CurrentThread.Name.Length; }) { Name = "name" };
            named.Start();
            Show.Line("join", named.Join(10000) + " " + sum + " " + (Thread.CurrentThread.ManagedThreadId != named.ManagedThreadId) + " " + Thread.CurrentThread.IsThreadPoolThread);

            object shared = null;
            string first = (string)Interlocked.CompareExchange(ref shared, "a", null), second = (string)Interlocked.CompareExchange(ref shared, "b", null), third = (string)Interlocked.Exchange(ref shared, "c");
            long big = 5;
            double real = 1.5;
            Show.Line("interlocked", (first ?? "null") + second + third + shared + Interlocked.Increment(ref big) + Interlocked.Decrement(ref big) + Interlocked.Exchange(ref big, 9) + Interlocked.CompareExchange(ref big, 10, 9) + Interlocked.Read(ref big)
                + Interlocked.Exchange(ref real, 2.5) + Interlocked.CompareExchange(ref real, 3, 2.5) + Volatile.Read(ref real_));

            var local = new ThreadLocal<int>(() => 7);
            int other = 0;
            local.Value = 1;
            var asks = new Thread(() => other = local.Value);
            asks.Start();
            asks.Join();
            Show.Line("local", local.Value + " " + other + " " + local.IsValueCreated);
        }

        private static int real_ = 4;

        private static void Events()
        {
            var auto = new AutoResetEvent(false);
            var manual = new ManualResetEvent(false);
            int count = 0;
            var t = new Thread(() =>
            {
                for (int i = 0; i < 3; i++)
                {
                    auto.WaitOne();
                    count++;
                    manual.Set();
                }
            });
            t.Start();
            for (int i = 0; i < 3; i++)
            {
                auto.Set();
                manual.WaitOne();
                manual.Reset();
            }
            t.Join();
            Show.Line("events", count + " " + auto.WaitOne(0) + manual.WaitOne(1) + WaitHandle.WaitAny(new WaitHandle[] { auto, new ManualResetEvent(true) }) + (WaitHandle.WaitAny(new WaitHandle[] { auto }, 5) == WaitHandle.WaitTimeout)
                + WaitHandle.WaitAll(new WaitHandle[] { new ManualResetEvent(true), new AutoResetEvent(true) }, 100));

            var slim = new ManualResetEventSlim();
            ThreadPool.QueueUserWorkItem(_ => slim.Set());
            slim.Wait();
            var cancel = new CancellationTokenSource();
            slim.Reset();
            cancel.CancelAfter(10);
            Show.Line("slim", slim.IsSet + Try(() => slim.Wait(cancel.Token)));

            var gate = new SemaphoreSlim(2, 3);
            int inside = 0, most = 0;
            Task[] users = Enumerable.Range(0, 6).Select(i => Task.Run(async () =>
            {
                await gate.WaitAsync();
                int now = Interlocked.Increment(ref inside);
                lock (gate)
                    most = Math.Max(most, now);
                await Task.Delay(2);
                Interlocked.Decrement(ref inside);
                gate.Release();
            })).ToArray();
            Task.WaitAll(users);
            Show.Line("semaphore", (most <= 2) + " " + gate.CurrentCount + gate.Wait(0) + gate.Wait(0) + gate.Wait(5) + gate.WaitAsync(5).Result + gate.Release(3) + Try(() => gate.Release()));
            var old = new Semaphore(1, 2);
            Show.Line("old", "" + old.WaitOne(0) + old.WaitOne(0) + old.Release(2) + Try(() => old.Release()));

            var mutex = new Mutex();
            Show.Line("mutex", "" + mutex.WaitOne() + mutex.WaitOne() + Task.Factory.StartNew(() => mutex.WaitOne(0), TaskCreationOptions.LongRunning).Result);
            mutex.ReleaseMutex();
            mutex.ReleaseMutex();
            Show.Line("mutex", Try(() => mutex.ReleaseMutex()));

            var down = new CountdownEvent(3);
            for (int i = 0; i < 3; i++)
                ThreadPool.QueueUserWorkItem(_ => down.Signal());
            down.Wait();
            Show.Line("countdown", down.IsSet + " " + down.CurrentCount + Try(() => down.Signal()) + down.TryAddCount());

            var log = new StringBuilder();
            int arrived = 0;
            using (var barrier = new Barrier(3, b => log.Append(b.CurrentPhaseNumber).Append(':').Append(arrived).Append(' ')))
            {
                Action phases = () =>
                {
                    for (int i = 0; i < 4; i++)
                    {
                        Interlocked.Increment(ref arrived);
                        barrier.SignalAndWait();
                    }
                };
                Parallel.Invoke(new ParallelOptions { MaxDegreeOfParallelism = 1 }, () => Task.WaitAll(Task.Factory.StartNew(phases, TaskCreationOptions.LongRunning), Task.Factory.StartNew(phases, TaskCreationOptions.LongRunning), Task.Factory.StartNew(phases, TaskCreationOptions.LongRunning)));
            }
            Show.Line("barrier", log.ToString());

            var rw = new ReaderWriterLockSlim();
            int value = 0, bad = 0;
            Parallel.For(0, 200, i =>
            {
                if (i % 10 == 0)
                {
                    rw.EnterWriteLock();
                    value++;
                    value++;
                    rw.ExitWriteLock();
                }
                else
                {
                    rw.EnterReadLock();
                    if (value % 2 != 0)
                        Interlocked.Increment(ref bad);
                    rw.ExitReadLock();
                }
            });
            rw.EnterUpgradeableReadLock();
            rw.EnterWriteLock();
            Show.Line("rwlock", value + " " + bad + rw.IsWriteLockHeld + rw.IsReadLockHeld + rw.IsUpgradeableReadLockHeld);
            rw.ExitWriteLock();
            rw.ExitUpgradeableReadLock();
            Show.Line("rwlock", "" + rw.IsWriteLockHeld + rw.TryEnterReadLock(0));

            int made = 0;
            var lazy = new Lazy<string>(() => "made" + Interlocked.Increment(ref made));
            Parallel.For(0, 20, i => { if (lazy.Value != "made1") Interlocked.Increment(ref bad); });
            var fails = new Lazy<int>(() => throw new InvalidOperationException("n" + made++));
            Show.Line("lazy", lazy.ToString() + bad + Try(() => { int x = fails.Value; }) + Try(() => { int x = fails.Value; }) + new Lazy<int>(() => 1));

            int ticks = 0;
            var done = new ManualResetEvent(false);
            using (new Timer(_ => { if (Interlocked.Increment(ref ticks) == 3) done.Set(); }, null, 1, 1))
                done.WaitOne();
            Show.Line("timer", (Volatile.Read(ref ticks) >= 3).ToString());
            /* Disposed while the time ends: the timer must not throw. */
            for (int i = 0; i < 40; i++)
                using (var source = new CancellationTokenSource(1))
                using (CancellationTokenSource.CreateLinkedTokenSource(source.Token, default(CancellationToken)))
                    Thread.Sleep(1);
        }

        /* ---- Tasks ---- */

        private static void Plain()
        {
            Task<int> t = Task.Run(() => 6 * 7);
            Show.Line("run", t.Result + " " + t.Status + t.IsCompleted + t.IsFaulted);
            Task bad = Task.Run(() => throw new InvalidOperationException("bad"));
            Show.Line("bad", Try(() => bad.Wait()) + bad.Status + bad.Exception.InnerException.Message + Try(() => bad.GetAwaiter().GetResult()));
            var many = Task.WhenAll(Task.Run(() => 1), Task.FromResult(2), Task.Run(() => 3));
            Show.Line("all", string.Join(",", many.Result));
            Show.Line("all", Try(() => Task.WhenAll(Task.FromException(new Exception("x")), Task.CompletedTask, Task.FromException(new ArgumentException("y"))).Wait()) + Try(() => Task.WaitAll(bad, Task.FromCanceled(new CancellationToken(true)))));
            Show.Line("any", Task.WhenAny(new TaskCompletionSource<int>().Task, Task.FromResult(5)).Result.Result + " " + Task.WaitAny(new TaskCompletionSource<int>().Task, Task.CompletedTask) + Task.WaitAny(new Task[] { new TaskCompletionSource<int>().Task }, 5));
            Show.Line("continue", Task.Run(() => 5).ContinueWith(x => x.Result + 1).ContinueWith(x => "r" + x.Result).Result + bad.ContinueWith(x => x.Exception.InnerExceptions.Count).Result
                + bad.ContinueWith(x => 1, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously).Result + Try(() => bad.ContinueWith(x => { }, TaskContinuationOptions.OnlyOnRanToCompletion).Wait()));

            var source = new TaskCompletionSource<string>("state");
            Task<int> length = source.Task.ContinueWith(x => x.Result.Length, TaskContinuationOptions.ExecuteSynchronously);
            Show.Line("source", source.Task.Status + " " + source.Task.AsyncState + length.IsCompleted);
            source.SetResult("four");
            Show.Line("source", length.Result + " " + source.TrySetCanceled() + Try(() => source.SetResult("")));

            var cancel = new CancellationTokenSource();
            Task canceled = Task.Run(() => { cancel.Cancel(); cancel.Token.ThrowIfCancellationRequested(); }, cancel.Token);
            Show.Line("cancel", Try(() => canceled.Wait()) + canceled.Status + Try(() => canceled.GetAwaiter().GetResult()) + Task.Run(() => 1, cancel.Token).Status_() + Try(() => cancel.Token.ThrowIfCancellationRequested()));
            var linked = new CancellationTokenSource();
            var both = CancellationTokenSource.CreateLinkedTokenSource(linked.Token, new CancellationToken());
            var order = new StringBuilder();
            both.Token.Register(() => order.Append('a'));
            CancellationTokenRegistration gone = both.Token.Register(() => order.Append('b'));
            both.Token.Register(o => order.Append(o), "c");
            gone.Dispose();
            linked.Cancel();
            both.Token.Register(() => order.Append('d'));
            Show.Line("linked", both.IsCancellationRequested + order.ToString() + Try(() => Task.Delay(-1, both.Token).Wait()));
            Show.Line("fresh", Try(() => new Task(() => { }).Wait(3) .ToString()) + new Task(() => { }).Status + Try(() => { var x = new Task(() => { }); x.RunSynchronously(); x.Start(); }));

            Show.Line("aggregate", new AggregateException("m", new AggregateException(new Exception("1"), new ArgumentException("2")), new Exception("3")).Flatten().InnerExceptions.Count
                + Try(() => new AggregateException(new Exception("1"), new ArgumentException("2")).Handle(x => x is ArgumentException)) + new AggregateException(new Exception("i")).Message);
        }

        private static TaskStatus Status_(this Task t)
        {
            try
            {
                t.Wait();
            }
            catch (AggregateException)
            {
            }
            return t.Status;
        }

        private static void Loops()
        {
            var sum = new long[1];
            ParallelLoopResult r = Parallel.For(0, 1000, i => Interlocked.Add(ref sum[0], i));
            Show.Line("for", sum[0] + " " + r.IsCompleted);
            r = Parallel.For(0, 1000, (i, s) => { if (i == 10) s.Break(); });
            Show.Line("break", r.IsCompleted + " " + r.LowestBreakIteration);
            r = Parallel.ForEach(new[] { "a", "b" }, (s, state) => state.Stop());
            Show.Line("stop", r.IsCompleted + " " + r.LowestBreakIteration.HasValue);
            Show.Line("fails", Try(() => Parallel.For(0, 3, new ParallelOptions { MaxDegreeOfParallelism = 1 }, i => { if (i == 1) throw new Exception("i" + i); })));
        }

        private static void Shared()
        {
            var queue = new ConcurrentQueue<int>(new[] { 1, 2 });
            var stack = new ConcurrentStack<int>();
            var bag = new ConcurrentBag<int>();
            var map = new ConcurrentDictionary<int, int>();
            Parallel.For(0, 500, i =>
            {
                queue.Enqueue(i);
                stack.Push(i);
                bag.Add(i);
                map.AddOrUpdate(i % 7, 1, (k, v) => v + 1);
            });
            Show.Line("concurrent", queue.Count + " " + stack.Sum() + " " + bag.OrderBy(x => x).Skip(3).First() + " " + string.Join(",", map.OrderBy(p => p.Key).Select(p => p.Key + "=" + p.Value)));
            Show.Line("queue", "" + queue.TryDequeue(out int a) + a + queue.TryPeek(out a) + a + stack.TryPop(out a) + map.TryGetValue(9, out a) + a + map.GetOrAdd(9, k => k * 2) + map.TryUpdate(9, 1, 2) + map.TryRemove(9, out a) + a + map.Count + map.ContainsKey(1));
            using (var work = new BlockingCollection<int>(3))
            {
                Task<int> consumer = Task.Run(() => work.GetConsumingEnumerable().Sum());
                for (int i = 1; i <= 100; i++)
                    work.Add(i);
                work.CompleteAdding();
                Show.Line("blocking", consumer.Result + " " + work.IsCompleted + Try(() => work.Add(1)) + work.TryTake(out a) + Try(() => work.Take()));
            }
        }

        /* ---- async ---- */

        private static async Task<int> Add(int a, int b)
        {
            await Task.Yield();
            return a + b;
        }

        private static async Task<string> Steps(StringBuilder log)
        {
            log.Append("start ");
            int x = 1;
            for (int i = 0; i < 5; i++)
            {
                x += await Add(x, i);
                if (i % 2 == 0)
                    await Task.Delay(1);
                log.Append(x).Append(' ');
            }
            try
            {
                await Fails(x);
            }
            catch (InvalidOperationException e) when (e.Message.Length > 2)
            {
                log.Append(e.Message);
                await Task.Delay(1).ConfigureAwait(false);
                log.Append(" caught ");
            }
            finally
            {
                await Task.Yield();
                log.Append("finally ");
            }
            return "end";
        }

        private static async Task Fails(int x)
        {
            await Task.Delay(1);
            throw new InvalidOperationException("fails " + x);
        }

        private static async Task Now() { throw new ArgumentException("at once"); }
        private static async ValueTask<int> Value(bool wait)
        {
            if (wait)
                await Task.Yield();
            return wait ? 1 : 2;
        }

        private static async ValueTask Nothing() { await Value(true); }
        private static async Task<long> Deep(int n) => n == 0 ? 0 : 1 + await Deep(n - 1);

        private static async Task<long> DeepWait(int n)
        {
            if (n == 0)
            {
                await Task.Yield();
                return 0;
            }
            return 1 + await DeepWait(n - 1);
        }

        private static async IAsyncEnumerable<int> Count(int n, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token = default)
        {
            try
            {
                for (int i = 0; i < n; i++)
                {
                    if (i % 2 == 1)
                        await Task.Delay(1);
                    token.ThrowIfCancellationRequested();
                    yield return i;
                }
            }
            finally
            {
                await Task.Yield();
                Interlocked.Increment(ref closed);
            }
        }

        private static int closed;

        private sealed class Resource : IAsyncDisposable
        {
            public async ValueTask DisposeAsync()
            {
                await Task.Yield();
                closed += 10;
            }
        }

        private static async Task Streams()
        {
            int sum = 0;
            await foreach (int i in Count(6))
                sum += i;
            await foreach (int i in Count(100).ConfigureAwait(false))
                if (i == 3)
                    break;
            await using (new Resource())
                sum += 100;
            var cancel = new CancellationTokenSource();
            string end = "none";
            try
            {
                await foreach (int i in Count(10).WithCancellation(cancel.Token))
                    if (i == 2)
                        cancel.Cancel();
            }
            catch (OperationCanceledException)
            {
                end = "canceled";
            }
            Show.Line("streams", sum + " " + closed + " " + end);
        }

        private static async Task Files()
        {
            await File.WriteAllTextAsync("async.txt", "one\ntwo\n");
            using (var from = new FileStream("async.txt", FileMode.Open))
            using (var to = new MemoryStream())
            {
                await from.CopyToAsync(to);
                byte[] bytes = to.ToArray();
                await to.WriteAsync(bytes, 0, 3);
                to.Position = 0;
                var reader = new StreamReader(to);
                Show.Line("files", await reader.ReadLineAsync() + "|" + await reader.ReadToEndAsync() + "|" + from.Position);
            }
            await using (var writer = new StreamWriter("async.txt"))
            {
                await writer.WriteLineAsync("three");
                await writer.FlushAsync();
            }
            Show.Line("files", (await File.ReadAllLinesAsync("async.txt"))[0]);
            try
            {
                await File.ReadAllTextAsync("async-missing.txt");
            }
            catch (FileNotFoundException)
            {
                Show.Line("files", "missing");
            }
            File.Delete("async.txt");
        }

        private static async void Fire(TaskCompletionSource<int> done)
        {
            await Task.Yield();
            done.SetResult(3);
        }

        private static async Task Async()
        {
            var log = new StringBuilder();
            log.Append(await Steps(log));
            Show.Line("steps", log.ToString());
            Task now = Now();
            Show.Line("now", now.Status + Try(() => now.GetAwaiter().GetResult()));
            Show.Line("values", await Value(true) + await Value(false) + " " + Value(false).IsCompletedSuccessfully + await Value(true).AsTask() + await new ValueTask<int>(8));
            await Nothing();
            Show.Line("deep", await Deep(200) + " " + await DeepWait(500));
            int[] all = await Task.WhenAll(Enumerable.Range(0, 20).Select(i => Add(i, i)));
            Show.Line("all", string.Join(",", all));
            var done = new TaskCompletionSource<int>();
            Fire(done);
            Show.Line("void", (await done.Task).ToString());
            Func<int, Task<int>> twice = async x => { await Task.Yield(); return x * 2; };
            Show.Line("lambda", (await twice(await twice(4))).ToString());
            Show.Line("unwrap", (await Task.Run(() => twice(3))).ToString() + await await Task.FromResult(Task.FromResult(9)));
            try
            {
                await Task.WhenAll(Now(), Fails(1)); /* the error that comes first is thrown, so the order must not depend on the time */
            }
            catch (Exception e)
            {
                Show.Line("first", e.Message);
            }
            var cancel = new CancellationTokenSource(5);
            try
            {
                await Task.Delay(-1, cancel.Token);
            }
            catch (TaskCanceledException e)
            {
                Show.Line("canceled", e.Message + (e.CancellationToken == cancel.Token));
            }
            var info = ExceptionDispatchInfo.Capture(new ArgumentException("again"));
            Show.Line("dispatch", Try(() => info.Throw()));
            await Streams();
            await Files();
        }

        public static void Run()
        {
            Threads();
            Events();
            Plain();
            Loops();
            Shared();
            Async().Wait();
        }
    }
}
