using System;
using System.Collections.Generic;
using NUnit.Framework;
using Sanguo.Streaming;

namespace Sanguo.Tests
{
    public sealed class SharedResourcePoolTests
    {
        private sealed class Source : ISharedResourceSource
        {
            public readonly List<string> keys = new();
            public readonly List<Action<object, string>> callbacks = new();
            public readonly List<object> released = new();
            public bool synchronousFailure;
            public void Load(string key, Action<object, string> completed)
            {
                keys.Add(key);
                callbacks.Add(completed);
                if (synchronousFailure)
                    throw new InvalidOperationException("load failed");
            }

            public void Release(object value) => released.Add(value);
        }

        private Source source;
        private SharedResourcePool pool;
        private List<Exception> errors;
        [SetUp]
        public void Setup()
        {
            source = new Source();
            errors = new List<Exception>();
            pool = new SharedResourcePool(source, 2, errors.Add);
        }

        [TearDown]
        public void Cleanup() => pool.Dispose();
        [Test]
        public void PendingConsumersShareOneLoadAndLastLeaseUnloadsExactlyOnce()
        {
            SharedResourcePool.Lease a = null, b = null;
            pool.Acquire("atlas", (lease, error) => a = lease);
            pool.Acquire("atlas", (lease, error) => b = lease);
            Assert.That(source.keys.Count, Is.EqualTo(1));
            var value = new object ();
            source.callbacks[0](value, null);
            Assert.That(a.Value, Is.SameAs(value));
            Assert.That(b.Value, Is.SameAs(value));
            Assert.That(pool.LeaseCount, Is.EqualTo(2));
            a.Dispose();
            a.Dispose();
            Assert.That(source.released, Is.Empty);
            b.Dispose();
            b.Dispose();
            Assert.That(source.released, Is.EqualTo(new[] { value }));
            Assert.That(pool.IsQuiescent, Is.True);
            Assert.Throws<ObjectDisposedException>(() =>
            {
                var ignored = a.Value;
            });
        }

        [Test]
        public void CancelOnePendingSubscriberDoesNotCancelTheOther()
        {
            int canceledCalls = 0;
            SharedResourcePool.Lease live = null;
            var request = pool.Acquire("atlas", (lease, error) => canceledCalls++);
            pool.Acquire("atlas", (lease, error) => live = lease);
            request.Dispose();
            source.callbacks[0](new object (), null);
            Assert.That(canceledCalls, Is.Zero);
            Assert.That(live, Is.Not.Null);
            Assert.That(pool.LeaseCount, Is.EqualTo(1));
            live.Dispose();
        }

        [Test]
        public void CancelAllDuringLoadReleasesLateResultWithoutDelivery()
        {
            int calls = 0;
            pool.Acquire("atlas", (lease, error) => calls++).Dispose();
            var value = new object ();
            source.callbacks[0](value, null);
            Assert.That(calls, Is.Zero);
            Assert.That(source.released, Is.EqualTo(new[] { value }));
            Assert.That(pool.IsQuiescent, Is.True);
        }

        [Test]
        public void ReturningBeforeCanceledLoadFinishesReusesPendingOperation()
        {
            pool.Acquire("atlas", (lease, error) => Assert.Fail()).Dispose();
            SharedResourcePool.Lease latest = null;
            pool.Acquire("atlas", (lease, error) => latest = lease);
            Assert.That(source.keys.Count, Is.EqualTo(1));
            source.callbacks[0](new object (), null);
            Assert.That(latest, Is.Not.Null);
            latest.Dispose();
        }

        [Test]
        public void DisposingDeliveredSubscriptionDoesNotStealItsConsumersLease()
        {
            SharedResourcePool.Lease owned = null;
            var request = pool.Acquire("atlas", (lease, error) => owned = lease);
            source.callbacks[0](new object (), null);
            request.Dispose();
            Assert.That(owned.IsReleased, Is.False);
            Assert.That(source.released, Is.Empty);
            owned.Dispose();
            Assert.That(source.released.Count, Is.EqualTo(1));
        }

        [Test]
        public void FailureNotifiesAllConsumersAndLaterAcquireRetries()
        {
            int calls = 0;
            for (int i = 0; i < 2; i++)
                pool.Acquire("atlas", (lease, error) =>
                {
                    Assert.That(lease, Is.Null);
                    Assert.That(error, Is.EqualTo("bad file"));
                    calls++;
                });
            source.callbacks[0](null, "bad file");
            Assert.That(calls, Is.EqualTo(2));
            Assert.That(pool.EntryCount, Is.Zero);
            SharedResourcePool.Lease retry = null;
            pool.Acquire("atlas", (lease, error) => retry = lease);
            Assert.That(source.keys.Count, Is.EqualTo(2));
            source.callbacks[1](new object (), null);
            retry.Dispose();
        }

        [Test]
        public void DuplicateCompletionDoesNotReleaseLiveValueButDisposesExtraValue()
        {
            SharedResourcePool.Lease owned = null;
            pool.Acquire("atlas", (lease, error) => owned = lease);
            var first = new object ();
            var extra = new object ();
            source.callbacks[0](first, null);
            source.callbacks[0](first, null);
            source.callbacks[0](extra, null);
            Assert.That(source.released, Is.EqualTo(new[] { extra }));
            Assert.That(owned.Value, Is.SameAs(first));
            owned.Dispose();
            source.callbacks[0](first, null);
            Assert.That(source.released, Is.EqualTo(new[] { extra, first }));
        }

        [Test]
        public void DuplicateFailureWithAValueReleasesItOnlyOnce()
        {
            pool.Acquire("atlas", (lease, error) => Assert.That(error, Is.Not.Null));
            var value = new object ();
            source.callbacks[0](value, "bad");
            source.callbacks[0](value, "bad");
            Assert.That(source.released, Is.EqualTo(new[] { value }));
        }

        [Test]
        public void PoolDisposalInvalidatesReadyLeasesAndDrainsPendingLoads()
        {
            SharedResourcePool.Lease owned = null;
            pool.Acquire("ready", (lease, error) => owned = lease);
            source.callbacks[0](new object (), null);
            int calls = 0;
            pool.Acquire("pending", (lease, error) => calls++);
            pool.Dispose();
            pool.Dispose();
            Assert.That(owned.IsReleased, Is.True);
            owned.Dispose();
            Assert.That(pool.ActiveLoads, Is.EqualTo(1));
            source.callbacks[1](new object (), null);
            Assert.That(calls, Is.Zero);
            Assert.That(source.released.Count, Is.EqualTo(2));
            Assert.That(pool.IsQuiescent, Is.True);
            Assert.Throws<ObjectDisposedException>(() => pool.Acquire("new", (lease, error) =>
            {
            }));
        }

        [Test]
        public void ConsumerExceptionReleasesItsLeaseAndDoesNotBlockOtherConsumer()
        {
            pool.Acquire("atlas", (lease, error) => throw new InvalidOperationException("consumer"));
            SharedResourcePool.Lease other = null;
            pool.Acquire("atlas", (lease, error) => other = lease);
            source.callbacks[0](new object (), null);
            Assert.That(errors.Count, Is.EqualTo(1));
            Assert.That(other.IsReleased, Is.False);
            Assert.That(source.released, Is.Empty);
            other.Dispose();
        }

        [Test]
        public void ImmediateReleaseInsideFirstCallbackDoesNotUnloadBeforeSecondDelivery()
        {
            pool.Acquire("atlas", (lease, error) => lease.Dispose());
            SharedResourcePool.Lease second = null;
            pool.Acquire("atlas", (lease, error) => second = lease);
            source.callbacks[0](new object (), null);
            Assert.That(second.IsReleased, Is.False);
            Assert.That(source.released, Is.Empty);
            second.Dispose();
        }

        [Test]
        public void CallbackCanAcquireTheSameReadyResourceReentrantly()
        {
            SharedResourcePool.Lease nested = null;
            pool.Acquire("atlas", (lease, error) =>
            {
                pool.Acquire("atlas", (next, failure) => nested = next);
                lease.Dispose();
            });
            source.callbacks[0](new object (), null);
            Assert.That(source.keys.Count, Is.EqualTo(1));
            Assert.That(nested.IsReleased, Is.False);
            nested.Dispose();
        }

        [Test]
        public void ConcurrentLimitQueuesAndSkipsCanceledUnstartedWork()
        {
            var leases = new List<SharedResourcePool.Lease>();
            pool.Acquire("a", (lease, error) => leases.Add(lease));
            pool.Acquire("b", (lease, error) => leases.Add(lease));
            pool.Acquire("c", (lease, error) => Assert.Fail()).Dispose();
            pool.Acquire("d", (lease, error) => leases.Add(lease));
            Assert.That(source.keys, Is.EqualTo(new[] { "a", "b" }));
            source.callbacks[0](new object (), null);
            Assert.That(source.keys, Is.EqualTo(new[] { "a", "b", "d" }));
            source.callbacks[1](new object (), null);
            source.callbacks[2](new object (), null);
            foreach (var lease in leases)
                lease.Dispose();
            Assert.That(pool.IsQuiescent, Is.True);
        }

        [Test]
        public void SynchronousProviderFailureDoesNotCorruptActiveLoadCount()
        {
            source.synchronousFailure = true;
            int calls = 0;
            for (int i = 0; i < 20; i++)
                pool.Acquire("a", (lease, error) =>
                {
                    calls++;
                    Assert.That(lease, Is.Null);
                });
            Assert.That(calls, Is.EqualTo(20));
            Assert.That(pool.ActiveLoads, Is.Zero);
            Assert.That(pool.IsQuiescent, Is.True);
        }

        [Test]
        public void CallbackCanCancelItsPeerBeforeReservedLeaseDelivery()
        {
            IDisposable peer = null;
            pool.Acquire("atlas", (lease, error) =>
            {
                peer.Dispose();
                lease.Dispose();
            });
            int calls = 0;
            peer = pool.Acquire("atlas", (lease, error) => calls++);
            source.callbacks[0](new object (), null);
            Assert.That(calls, Is.Zero);
            Assert.That(source.released.Count, Is.EqualTo(1));
            Assert.That(pool.IsQuiescent, Is.True);
        }

        [Test]
        public void DisposalFromConsumerCallbackSuppressesRemainingDeliveries()
        {
            SharedResourcePool.Lease first = null;
            pool.Acquire("atlas", (lease, error) =>
            {
                first = lease;
                pool.Dispose();
            });
            int calls = 0;
            pool.Acquire("atlas", (lease, error) => calls++);
            source.callbacks[0](new object (), null);
            Assert.That(first.IsReleased, Is.True);
            Assert.That(calls, Is.Zero);
            Assert.That(source.released.Count, Is.EqualTo(1));
            Assert.That(pool.IsQuiescent, Is.True);
        }

        [Test]
        public void DisposalFromFailureCallbackSuppressesRemainingFailureDeliveries()
        {
            int first = 0, second = 0;
            pool.Acquire("atlas", (lease, error) =>
            {
                first++;
                pool.Dispose();
            });
            pool.Acquire("atlas", (lease, error) => second++);
            source.callbacks[0](null, "LOAD_FAILED");
            Assert.That(first, Is.EqualTo(1));
            Assert.That(second, Is.Zero);
            Assert.That(pool.IsQuiescent, Is.True);
        }

        [Test]
        public void BadArgumentsAreRejectedBeforeStartingLoads()
        {
            Assert.Throws<ArgumentException>(() => pool.Acquire(" ", (lease, error) =>
            {
            }));
            Assert.Throws<ArgumentNullException>(() => pool.Acquire("a", null));
            Assert.That(source.keys, Is.Empty);
        }
    }
}
