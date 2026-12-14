using System;
using System.Collections.Generic;
using System.Linq;

namespace Sanguo.Streaming
{
    // Both completion and release must run on the Unity main thread.
    public interface ISharedResourceSource
    {
        void Load(string key, Action<object, string> completed);
        void Release(object value);
    }

    public sealed class SharedResourcePool : IDisposable
    {
        internal sealed class Entry
        {
            public string key;
            public object value;
            public WeakReference<object> completionValue;
            public bool started, completed, invalidated;
            public int references;
            public readonly List<Subscription> subscribers = new();
        }

        internal sealed class Subscription : IDisposable
        {
            public Action<Lease, string> callback;
            public bool canceled, delivered;
            public void Dispose()
            {
                if (!delivered)
                {
                    canceled = true;
                    callback = null;
                }
            }
        }

        public sealed class Lease : IDisposable
        {
            private readonly SharedResourcePool pool;
            private readonly Entry entry;
            private bool released;
            public string Key => entry.key;
            public bool IsReleased => released || entry.invalidated;
            public object Value => !IsReleased ? entry.value : throw new ObjectDisposedException(nameof(Lease));

            internal Lease(SharedResourcePool pool, Entry entry)
            {
                this.pool = pool;
                this.entry = entry;
            }

            public void Dispose()
            {
                if (IsReleased)
                    return;
                released = true;
                pool.Return(entry);
            }
        }

        private readonly ISharedResourceSource source;
        private readonly int concurrency;
        private readonly Action<Exception> callbackError;
        private readonly Dictionary<string, Entry> entries = new(StringComparer.Ordinal);
        private readonly Queue<Entry> queue = new();
        private bool disposed, pumping;
        public int ActiveLoads { get; private set; }
        public int EntryCount => entries.Count;
        public int LeaseCount => entries.Values.Sum(x => x.references);
        public bool IsQuiescent => ActiveLoads == 0 && entries.Count == 0;

        public SharedResourcePool(ISharedResourceSource source, int maxConcurrentLoads = 4, Action<Exception> callbackError = null)
        {
            this.source = source ?? throw new ArgumentNullException(nameof(source));
            if (maxConcurrentLoads < 1)
                throw new ArgumentOutOfRangeException(nameof(maxConcurrentLoads));
            concurrency = maxConcurrentLoads;
            this.callbackError = callbackError ?? UnityEngine.Debug.LogException;
        }

        public IDisposable Acquire(string key, Action<Lease, string> completed)
        {
            if (disposed)
                throw new ObjectDisposedException(nameof(SharedResourcePool));
            if (string.IsNullOrWhiteSpace(key))
                throw new ArgumentException("Resource key is required.", nameof(key));
            if (completed == null)
                throw new ArgumentNullException(nameof(completed));
            var subscriber = new Subscription
            {
                callback = completed
            };
            if (entries.TryGetValue(key, out var entry))
            {
                if (entry.completed)
                    Deliver(entry, subscriber);
                else
                    entry.subscribers.Add(subscriber);
            }
            else
            {
                entry = new Entry
                {
                    key = key
                };
                entry.subscribers.Add(subscriber);
                entries.Add(key, entry);
                queue.Enqueue(entry);
                Pump();
            }

            return subscriber;
        }

        private void Pump()
        {
            if (disposed || pumping)
                return;
            pumping = true;
            try
            {
                while (ActiveLoads < concurrency && queue.Count > 0)
                {
                    var entry = queue.Dequeue();
                    if (!entry.subscribers.Any(x => !x.canceled))
                    {
                        Forget(entry);
                        continue;
                    }

                    entry.started = true;
                    ActiveLoads++;
                    try
                    {
                        source.Load(entry.key, (value, error) => Complete(entry, value, error));
                    }
                    catch (Exception error)
                    {
                        if (!entry.completed)
                            Complete(entry, null, error.Message);
                        else
                            Report(error);
                    }
                }
            }
            finally
            {
                pumping = false;
            }
        }

        private void Complete(Entry entry, object value, string error)
        {
            if (entry.completed)
            {
                // A provider must not complete twice. Keep a handed-out value
                // alive; dispose a distinct unexpected result immediately.
                if (value != null && !(entry.completionValue != null && entry.completionValue.TryGetTarget(out var first) && ReferenceEquals(value, first)))
                    ReleaseValue(value);
                return;
            }

            entry.completed = true;
            entry.completionValue = value == null ? null : new WeakReference<object>(value);
            ActiveLoads--;
            if (value == null || error != null || disposed || entry.invalidated)
            {
                Forget(entry);
                if (value != null)
                    ReleaseValue(value);
                foreach (var subscriber in entry.subscribers.ToArray())
                {
                    // A failure callback can close the pool or cancel a peer.
                    // Recheck for every delivery and drop captured closures.
                    if (disposed || entry.invalidated || subscriber.canceled)
                        subscriber.Dispose();
                    else
                        NotifyFailure(subscriber, error ?? "LOAD_FAILED");
                }

                entry.subscribers.Clear();
                Pump();
                return;
            }

            entry.value = value;
            // Reserve all callback leases first. A callback may immediately
            // release its lease without unloading beneath later subscribers.
            var subscribers = entry.subscribers.Where(x => !x.canceled).ToArray();
            entry.subscribers.Clear();
            entry.references += subscribers.Length;
            foreach (var subscriber in subscribers)
            {
                if (disposed || entry.invalidated)
                {
                    subscriber.Dispose();
                    continue;
                }

                Deliver(entry, subscriber, reserved: true);
            }

            if (!entry.invalidated && entry.references == 0)
                Unload(entry);
            Pump();
        }

        private void Deliver(Entry entry, Subscription subscriber, bool reserved = false)
        {
            if (subscriber.canceled)
            {
                if (reserved)
                    Return(entry);
                return;
            }

            if (!reserved)
                entry.references++;
            subscriber.delivered = true;
            var lease = new Lease(this, entry);
            try
            {
                subscriber.callback(lease, null);
            }
            catch (Exception error)
            {
                lease.Dispose();
                Report(error);
            }
            finally
            {
                subscriber.callback = null;
            }
        }

        private void NotifyFailure(Subscription subscriber, string error)
        {
            subscriber.delivered = true;
            try
            {
                subscriber.callback(null, error);
            }
            catch (Exception exception)
            {
                Report(exception);
            }
            finally
            {
                subscriber.callback = null;
            }
        }

        private void Report(Exception error)
        {
            try
            {
                callbackError(error);
            }
            catch
            { /* A failing observer cannot retain native resources. */
            }
        }

        private void Return(Entry entry)
        {
            if (entry.invalidated)
                return;
            entry.references--;
            if (entry.references == 0)
                Unload(entry);
        }

        private void Forget(Entry entry)
        {
            if (entries.TryGetValue(entry.key, out var current) && ReferenceEquals(current, entry))
                entries.Remove(entry.key);
        }

        private void Unload(Entry entry)
        {
            Forget(entry);
            entry.invalidated = true;
            var value = entry.value;
            entry.value = null;
            if (value != null)
                ReleaseValue(value);
        }

        private void ReleaseValue(object value)
        {
            try
            {
                source.Release(value);
            }
            catch (Exception error)
            {
                Report(error);
            }
        }

        public void Dispose()
        {
            if (disposed)
                return;
            disposed = true;
            foreach (var entry in entries.Values.ToArray())
            {
                foreach (var subscriber in entry.subscribers)
                    subscriber.Dispose();
                if (entry.completed)
                    Unload(entry);
                else
                    entry.invalidated = true;
            }

            entries.Clear();
            queue.Clear();
        }
    }
}
