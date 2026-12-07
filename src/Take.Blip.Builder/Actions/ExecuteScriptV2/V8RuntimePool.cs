using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.ClearScript.V8;

namespace Take.Blip.Builder.Actions.ExecuteScriptV2
{
    /// <summary>
    /// V8 runtimes reused for a few scripts each, instead of one runtime (isolate) per script.
    /// Used by <see cref="ExecuteScriptV2Action"/> when
    /// <see cref="Hosting.IConfiguration.ExecuteScriptV2RuntimeReuse"/> is on.
    /// </summary>
    /// <remarks>
    /// <para>Creating the isolate is most of what a short script costs. A runtime kept forever is worse:
    /// the contexts of the scripts that ran in it pile up as garbage, the heap grows past the script
    /// limit and V8 collects all the time. Kept for <see cref="UsesPerRuntime"/> scripts, its heap stays
    /// a fraction of the limit and the isolate is paid once per that many scripts.</para>
    /// <para>Isolation: every script still gets a new engine, that is a new V8 context, with its own
    /// global object, built-ins and prototypes; nothing a script defines is seen by the next. On top of
    /// that, a runtime serves one script at a time and only one key - the bot and the user - so an
    /// isolate is never shared between customers. It is dropped after any failure, and when what is left
    /// of earlier scripts takes more than a quarter of the heap limit.</para>
    /// </remarks>
    public sealed class V8RuntimePool : IDisposable
    {
        /// <summary>The pool <see cref="ExecuteScriptV2Action"/> uses.</summary>
        public static readonly V8RuntimePool Shared = new V8RuntimePool();

        public const int UsesPerRuntime = 10;

        /// <summary>Idle runtimes kept per key.</summary>
        public const int IdlePerKey = 1;

        /// <summary>Idle runtimes kept in all; each holds a few MB of native memory.</summary>
        public const int IdleInAll = 64;

        /// <summary>An idle runtime older than this is let go.</summary>
        public static readonly TimeSpan IdleFor = TimeSpan.FromMinutes(1);

        private readonly object _sync = new object();
        private readonly Dictionary<string, Queue<Lease>> _idle = new Dictionary<string, Queue<Lease>>(StringComparer.Ordinal);
        private readonly Timer _sweep;
        private int _idleCount;
        private long _created;
        private bool _disposed;

        public V8RuntimePool()
            : this(TimeSpan.FromSeconds(30))
        {
        }

        /// <param name="sweepEvery">How often idle runtimes older than <see cref="IdleFor"/> are let go.</param>
        public V8RuntimePool(TimeSpan sweepEvery)
        {
            _sweep = new Timer(_ => Sweep(DateTime.UtcNow - IdleFor), null, sweepEvery, sweepEvery);
        }

        /// <summary>How many runtimes were created: what the pool saves is scripts minus this.</summary>
        public long Created => Interlocked.Read(ref _created);

        public int IdleCount
        {
            get
            {
                lock (_sync)
                {
                    return _idleCount;
                }
            }
        }

        /// <summary>The key of a script: the bot and the user it runs for.</summary>
        public static string KeyOf(IContext context) =>
            $"{context?.OwnerIdentity}\n{context?.UserIdentity}";

        /// <summary>A runtime for one script of <paramref name="key"/>, idle or new.</summary>
        public Lease Rent(string key)
        {
            key = key ?? string.Empty;
            lock (_sync)
            {
                if (_idle.TryGetValue(key, out var queue) && queue.Count > 0)
                {
                    _idleCount--;
                    var lease = queue.Dequeue();
                    if (queue.Count == 0)
                    {
                        _idle.Remove(key);
                    }
                    return lease;
                }
            }

            Interlocked.Increment(ref _created);
            return new Lease(key, new V8Runtime());
        }

        /// <summary>
        /// Gives the runtime back after its script. <paramref name="healthy"/> false (the script failed,
        /// timed out or hit the heap limit) drops it.
        /// </summary>
        public void Return(Lease lease, bool healthy, ulong heapLimit)
        {
            if (lease == null)
            {
                return;
            }

            lease.Uses++;
            var keep = healthy
                && lease.Uses < UsesPerRuntime
                && (heapLimit == 0 || (ulong)lease.Runtime.GetHeapInfo().UsedHeapSize <= heapLimit / 4);
            if (keep)
            {
                lock (_sync)
                {
                    if (!_disposed && _idleCount < IdleInAll)
                    {
                        if (!_idle.TryGetValue(lease.Key, out var queue))
                        {
                            _idle[lease.Key] = queue = new Queue<Lease>();
                        }
                        if (queue.Count < IdlePerKey)
                        {
                            lease.IdleSince = DateTime.UtcNow;
                            queue.Enqueue(lease);
                            _idleCount++;
                            return;
                        }
                    }
                }
            }

            lease.Runtime.Dispose();
        }

        /// <summary>Lets go of the idle runtimes that have waited since before <paramref name="before"/>.</summary>
        public void Sweep(DateTime before)
        {
            var expired = new List<Lease>();
            lock (_sync)
            {
                foreach (var key in _idle.Keys.ToList())
                {
                    var queue = _idle[key];
                    var kept = new Queue<Lease>();
                    while (queue.Count > 0)
                    {
                        var lease = queue.Dequeue();
                        if (lease.IdleSince < before)
                        {
                            expired.Add(lease);
                        }
                        else
                        {
                            kept.Enqueue(lease);
                        }
                    }
                    if (kept.Count == 0)
                    {
                        _idle.Remove(key);
                    }
                    else
                    {
                        _idle[key] = kept;
                    }
                }
                _idleCount -= expired.Count;
            }

            foreach (var lease in expired)
            {
                lease.Runtime.Dispose();
            }
        }

        public void Dispose()
        {
            _sweep.Dispose();
            List<Lease> all;
            lock (_sync)
            {
                _disposed = true;
                all = _idle.Values.SelectMany(queue => queue).ToList();
                _idle.Clear();
                _idleCount = 0;
            }
            foreach (var lease in all)
            {
                lease.Runtime.Dispose();
            }
        }

        public sealed class Lease
        {
            internal Lease(string key, V8Runtime runtime)
            {
                Key = key;
                Runtime = runtime;
            }

            public string Key { get; }

            public V8Runtime Runtime { get; }

            public int Uses { get; internal set; }

            internal DateTime IdleSince { get; set; }
        }
    }
}
