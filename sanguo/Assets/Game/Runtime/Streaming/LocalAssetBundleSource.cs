using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;

namespace Sanguo.Streaming
{
    [Serializable]
    public sealed class BundleResourceDefinition
    {
        public string key, relativeFile, assetName, sha256;
        public uint crc;
        [NonSerialized] internal bool surface;
    }

    // AsyncOperation completion stays alive
    // independently of scene MonoBehaviours, so scene teardown cannot strand
    // an AssetBundle load whose coroutine was stopped.
    public sealed class LocalAssetBundleSource : ISharedResourceSource, IDisposable
    {
        [Serializable]
        public sealed class OperationSample
        {
            public string key, stage;
            public int frame;
            public double milliseconds;
        }
        private readonly List<OperationSample> operations = new();
        public IReadOnlyList<OperationSample> Operations => operations;
        private void Record(string key, string stage, long started)
        {
            if (operations.Count == 256) operations.RemoveAt(0);
            operations.Add(new OperationSample { key = key, stage = stage, frame = Time.frameCount,
                milliseconds = (System.Diagnostics.Stopwatch.GetTimestamp() - started) * 1000.0 / System.Diagnostics.Stopwatch.Frequency });
        }
        public sealed class BundleAsset
        {
            internal AssetBundle bundle;
            internal UnityEngine.Object asset;
            internal Mesh surfaceMesh;
            public bool Released { get; internal set; }
            public UnityEngine.Object Asset => !Released ? asset : throw new ObjectDisposedException(nameof(BundleAsset));
        }

        private readonly string root;
        private readonly Uri remoteRoot;
        private readonly Dictionary<string, BundleResourceDefinition> definitions;
        private readonly HashSet<BundleAsset> live = new();
        private readonly HashSet<UnityWebRequest> downloads = new();
        private readonly HashSet<UnityWebRequest> surfaceDownloads = new();

        internal bool ProtectCentreDownloads(bool overlapNextPair)
        {
            // After a cancelled idle request the other half of the row may
            // already be cached. Let the remaining transfer finish first.
            if (surfaceDownloads.Count == 1) return true;
            // With the small preview maps a full second round trip can end
            // after the pinch. Overlap after the initial head start, unless
            // both requests report slow progress. Some gzip responses report
            // zero until completion, so only trust a positive fraction here.
            if (overlapNextPair && surfaceDownloads.Count == 2)
            {
                foreach (var request in surfaceDownloads)
                    if (request.isDone || request.downloadProgress >= 1f / 3f || request.downloadProgress <= 0f)
                        return false;
                return true;
            }
            int early = 0;
            foreach (var request in surfaceDownloads)
                if (!request.isDone && request.downloadProgress < .68f && ++early == 2)
                    return true;
            return false;
        }
        private bool closed;
        private int activeLoads;
        private static int pendingLoads;
        public static int PendingNativeLoads => pendingLoads - PendingVerifications;
        public static int PendingVerifications { get; private set; }
        private int activeVerifications;
        public int ActiveNativeLoads => ActiveLoads - ActiveVerifications;
        public int ActiveVerifications
        {
            get => activeVerifications;
            private set { PendingVerifications += value - activeVerifications; activeVerifications = value; }
        }

        public int ActiveLoads
        {
            get => activeLoads;
            private set
            {
                pendingLoads += value - activeLoads;
                activeLoads = value;
            }
        }

        public int LoadedBundles { get; private set; }
        public int ReleasedBundles { get; private set; }
        public bool IsQuiescent => ActiveLoads == 0 && LoadedBundles == 0;

        public LocalAssetBundleSource(string directory, IEnumerable<BundleResourceDefinition> resources)
            : this(directory, resources, false)
        {
        }

        public static LocalAssetBundleSource FromHttp(string directory, IEnumerable<BundleResourceDefinition> resources)
            => new LocalAssetBundleSource(directory, resources, true);

        private LocalAssetBundleSource(string directory, IEnumerable<BundleResourceDefinition> resources, bool download)
        {
            if (string.IsNullOrWhiteSpace(directory))
                throw new ArgumentException("Bundle directory is required");
            if (download)
            {
                remoteRoot = new Uri(directory.TrimEnd('/') + "/", UriKind.Absolute);
                if ((remoteRoot.Scheme != Uri.UriSchemeHttp && remoteRoot.Scheme != Uri.UriSchemeHttps)
                    || remoteRoot.Query.Length != 0 || remoteRoot.Fragment.Length != 0)
                    throw new ArgumentException("Bundle directory must be an HTTP(S) URL without a query or fragment.");
            }
            else
                root = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (resources == null)
                throw new ArgumentNullException(nameof(resources));
            definitions = new Dictionary<string, BundleResourceDefinition>(StringComparer.Ordinal);
            var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var hashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var resource in resources)
            {
                if (resource == null || string.IsNullOrWhiteSpace(resource.key) || string.IsNullOrWhiteSpace(resource.assetName) || resource.sha256 == null || resource.sha256.Length != 64 || resource.sha256.Any(c => !Uri.IsHexDigit(c)) || definitions.ContainsKey(resource.key))
                    throw new ArgumentException("Bundle resource identity/hash is invalid or duplicated");
                string path = download ? ResolveHttp(resource.relativeFile).AbsoluteUri : Resolve(resource.relativeFile);
                if (!files.Add(path) || !hashes.Add(resource.sha256))
                    throw new ArgumentException("Each bundle must use one shared resource key/root asset");
                definitions.Add(resource.key, new BundleResourceDefinition { key = resource.key, relativeFile = resource.relativeFile, assetName = resource.assetName, sha256 = resource.sha256.ToLowerInvariant(), crc = resource.crc, surface = resource.surface });
            }
        }

        private Uri ResolveHttp(string relative)
        {
            if (string.IsNullOrWhiteSpace(relative) ||
                !relative.Split('/').All(segment => segment.Length != 0 && segment != "." && segment != ".." &&
                    segment.All(c => (c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9') || c == '-' || c == '_' || c == '.')))
                throw new ArgumentException("Bundle URL must be a relative path of file names.");
            return new Uri(remoteRoot, relative);
        }

        private string Resolve(string relative)
        {
            if (string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative))
                throw new ArgumentException("Bundle file must be relative to its content directory");
            string path = Path.GetFullPath(Path.Combine(root, relative));
            if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Bundle file escapes its content directory");
            return path;
        }

        public void Load(string key, Action<object, string> completed)
        {
            if (completed == null)
                throw new ArgumentNullException(nameof(completed));
            if (closed || key == null || !definitions.TryGetValue(key, out var definition))
            {
                completed(null, closed ? "SOURCE_CLOSED" : "LOAD_FAILED: unknown resource key");
                return;
            }

            if (remoteRoot != null)
            {
                BeginDownload(key, definition, completed);
                return;
            }

            string path = Resolve(definition.relativeFile);
            long hashStarted = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                if (new FileInfo(path).Length >= 1024 * 1024)
                {
                    if (SynchronizationContext.Current == null) throw new InvalidOperationException("Bundle verification requires the Unity main thread context");
                    ActiveLoads++; ActiveVerifications++;
                    VerifyLargeFile(key, definition, path, completed);
                    return;
                }
            }
            catch (Exception error)
            {
                completed(null, "LOAD_FAILED: " + error.Message);
                return;
            }
            string failure = VerifyFile(path, definition.sha256);
            Record(key, "hash", hashStarted);
            if (failure != null) { completed(null, failure); return; }
            BeginNative(key, definition, path, completed, false);
        }

        private static string VerifyFile(string path, string expected)
        {
            try
            {
                using var file = File.OpenRead(path);
                using var algorithm = SHA256.Create();
                string hash = BitConverter.ToString(algorithm.ComputeHash(file)).Replace("-", "").ToLowerInvariant();
                return hash == expected ? null : "LOAD_FAILED: bundle content hash mismatch";
            }
            catch (Exception error) { return "LOAD_FAILED: " + error.Message; }
        }

        private void BeginDownload(string key, BundleResourceDefinition definition, Action<object, string> completed)
        {
            var uri = new UriBuilder(ResolveHttp(definition.relativeFile)) { Query = "v=" + definition.sha256 };
            var request = UnityWebRequestAssetBundle.GetAssetBundle(uri.Uri, definition.crc);
            request.timeout = 15;
            UnityWebRequestAsyncOperation operation;
            try { operation = request.SendWebRequest(); }
            catch (Exception error)
            {
                request.Dispose();
                completed(null, "LOAD_FAILED: " + error.Message);
                return;
            }

            ActiveLoads++;
            downloads.Add(request);
            if (definition.surface) surfaceDownloads.Add(request);
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            operation.completed += _ =>
            {
                downloads.Remove(request);
                surfaceDownloads.Remove(request);
                AssetBundle bundle = null;
                string failure = null;
                try
                {
                    if (request.result == UnityWebRequest.Result.Success)
                        bundle = DownloadHandlerAssetBundle.GetContent(request);
                    else
                        failure = "LOAD_FAILED: " + request.error;
                }
                catch (Exception error) { failure = "LOAD_FAILED: " + error.Message; }
                finally { request.Dispose(); }
                Record(key, "download", started);
                CompleteBundle(key, definition, bundle, completed, failure);
            };
        }

        // Only file I/O and hashing run on the worker. The captured Unity
        // context and the awaited task outlive any scene MonoBehaviour.
        private async void VerifyLargeFile(string key, BundleResourceDefinition definition, string path, Action<object, string> completed)
        {
            await Task.Yield();
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            string failure = null;
            try
            {
                if (!closed) failure = await Task.Run(() => VerifyFile(path, definition.sha256));
            }
            catch (Exception error) { failure = "LOAD_FAILED: " + error.Message; }
            ActiveVerifications--;
            Record(key, "hash-worker", started);
            if (closed || failure != null)
            {
                ActiveLoads--;
                completed(null, closed ? "LOAD_CANCELED" : failure);
                return;
            }
            BeginNative(key, definition, path, completed, true);
        }

        private void BeginNative(string key, BundleResourceDefinition definition, string path, Action<object, string> completed, bool alreadyActive)
        {
            AssetBundleCreateRequest request;
            try
            {
                long begin = System.Diagnostics.Stopwatch.GetTimestamp();
                request = AssetBundle.LoadFromFileAsync(path);
                Record(key, "begin-bundle", begin);
            }
            catch (Exception error)
            {
                if (alreadyActive) ActiveLoads--;
                completed(null, "LOAD_FAILED: " + error.Message);
                return;
            }
            if (!alreadyActive) ActiveLoads++;
            long bundleStarted = System.Diagnostics.Stopwatch.GetTimestamp();
            request.completed += _ =>
            {
                Record(key, "wait-bundle", bundleStarted);
                CompleteBundle(key, definition, request.assetBundle, completed);
            };
        }

        private void CompleteBundle(string key, BundleResourceDefinition definition, AssetBundle bundle,
            Action<object, string> completed, string failure = null)
        {
            if (bundle == null)
            {
                ActiveLoads--;
                completed(null, closed ? "LOAD_CANCELED" : failure ?? "LOAD_FAILED: invalid bundle");
                return;
            }

            LoadedBundles++;
            if (closed || !bundle.Contains(definition.assetName))
            {
                Unload(bundle);
                ActiveLoads--;
                completed(null, closed ? "LOAD_CANCELED" : "LOAD_FAILED: missing asset");
                return;
            }

            AssetBundleRequest assetRequest;
            try
            {
                long begin = System.Diagnostics.Stopwatch.GetTimestamp();
                assetRequest = definition.surface
                    ? bundle.LoadAllAssetsAsync()
                    : bundle.LoadAssetAsync(definition.assetName);
                Record(key, "begin-asset", begin);
            }
            catch (Exception error)
            {
                Unload(bundle);
                ActiveLoads--;
                completed(null, "LOAD_FAILED: " + error.Message);
                return;
            }
            long assetStarted = System.Diagnostics.Stopwatch.GetTimestamp();
            assetRequest.completed += _ =>
            {
                Record(key, "wait-asset", assetStarted);
                ActiveLoads--;
                UnityEngine.Object asset = assetRequest.asset;
                Mesh mesh = null;
                if (!closed && definition.surface)
                {
                    var assets = assetRequest.allAssets;
                    asset = assets.OfType<Material>().FirstOrDefault();
                    mesh = assets.OfType<Mesh>().FirstOrDefault();
                }
                if (closed || !asset || (definition.surface && !mesh))
                {
                    Unload(bundle);
                    completed(null, closed ? "LOAD_CANCELED" : "LOAD_FAILED: missing asset");
                    return;
                }

                var value = new BundleAsset
                {
                    bundle = bundle,
                    asset = asset,
                    surfaceMesh = mesh
                };
                live.Add(value);
                long delivered = System.Diagnostics.Stopwatch.GetTimestamp();
                try { completed(value, null); }
                finally { Record(key, "deliver", delivered); }
            };
        }

        public void Release(object value)
        {
            if (value is not BundleAsset resource)
                throw new ArgumentException("Resource does not belong to this bundle source");
            if (resource.Released)
                return;
            if (!live.Remove(resource))
                throw new ArgumentException("Resource does not belong to this bundle source");
            resource.Released = true;
            try
            {
                Unload(resource.bundle);
            }
            finally
            {
                resource.bundle = null;
                resource.asset = null;
                resource.surfaceMesh = null;
            }
        }

        private void Unload(AssetBundle bundle)
        {
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            string key = bundle != null ? bundle.name : "missing";
            try
            {
                if (bundle != null)
                    bundle.Unload(true);
            }
            finally
            {
                LoadedBundles--;
                ReleasedBundles++;
                Record(key, "unload", started);
            }
        }

        // Ready leases remain valid until their consumers return them.
        // Pending operations drain through their completed callbacks.
        public void Dispose()
        {
            if (closed)
                return;
            closed = true;
            foreach (var request in downloads.ToArray())
                if (downloads.Contains(request))
                    request.Abort();
        }
    }
}
