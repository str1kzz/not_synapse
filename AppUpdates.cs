using System;
using System.IO;
using System.Net;
using System.Reflection;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;

namespace BarracudaOverlay
{
    internal enum UpdateState
    {
        Idle, Checking, Current, Available, Downloading, Verifying, Restarting, Installed,
        Missing, NetworkError, InvalidRelease, InstallError, Blocked, Restored
    }

    internal sealed class AppUpdates : IDisposable
    {
        private const int CheckInterval = 6 * 60 * 60 * 1000;
        private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        private readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        private readonly Func<string> restartBlocker;
        private readonly Action closeOverlay;
        private bool disposed;

        internal AppUpdates(UpdateState initialState, Func<string> restartBlocker, Action closeOverlay)
        {
            State = initialState;
            this.restartBlocker = restartBlocker;
            this.closeOverlay = closeOverlay;
            timer.Interval = initialState == UpdateState.Idle ? 5000 : CheckInterval;
            timer.Tick += async delegate
            {
                timer.Interval = CheckInterval;
                if (State != UpdateState.Blocked)
                    await CheckAsync();
            };
        }

        internal event Action Changed;
        internal UpdateState State { get; private set; }
        internal UpdateRelease Release { get; private set; }
        internal int Progress { get; private set; }
        internal string Blocker { get; private set; }
        internal bool Busy
        {
            get { return State == UpdateState.Checking || State == UpdateState.Downloading ||
                State == UpdateState.Verifying || State == UpdateState.Restarting; }
        }

        internal void Start() { timer.Start(); }

        internal async Task CheckAsync()
        {
            if (!disposed && !Busy)
                await CheckReleaseAsync(null, lifetime.Token);
        }

        private async Task<UpdateRelease> CheckReleaseAsync(Version approvedVersion, CancellationToken token)
        {
            Release = null;
            SetState(UpdateState.Checking);
            try
            {
                UpdateRelease found = await Task.Run(() => UpdateRelease.Fetch(token), token);
                if (disposed)
                    return null;
                if (found.Version > UpdateRelease.CurrentVersion)
                {
                    Release = found;
                    if (found.Version == approvedVersion)
                        return found;
                    SetState(UpdateState.Available);
                }
                else
                    SetState(UpdateState.Current);
            }
            catch (Exception ex)
            {
                if (!UpdateRelease.IsExpected(ex))
                    throw;
                if (!disposed)
                    SetState(ex is InvalidDataException ? UpdateState.InvalidRelease :
                        UpdateRelease.IsMissing(ex) ? UpdateState.Missing : UpdateState.NetworkError);
            }
            return null;
        }

        internal async Task InstallAsync()
        {
            if (disposed || Busy || Release == null || RestartIsBlocked())
                return;
            CancellationToken token = lifetime.Token;
            UpdateRelease release = await CheckReleaseAsync(Release.Version, token);
            if (release == null || disposed || RestartIsBlocked())
                return;

            Guid id = Guid.NewGuid();
            string directory = UpdateInstaller.GetDirectory(id);
            bool workerStarted = false;
            Progress = 0;
            SetState(UpdateState.Downloading);
            var report = new Progress<int>(value =>
            {
                if (disposed || State != UpdateState.Downloading)
                    return;
                if (value >= 100)
                    SetState(UpdateState.Verifying);
                else if (Progress != value)
                {
                    Progress = value;
                    SetState(UpdateState.Downloading);
                }
            });
            try
            {
                await Task.Run(() => UpdateInstaller.Stage(release, directory, report, token), token);
                if (disposed || RestartIsBlocked())
                    return;

                UpdateInstaller.StartWorker(id);
                workerStarted = true;
                SetState(UpdateState.Restarting);
                closeOverlay();
            }
            catch (Exception ex)
            {
                if (!UpdateRelease.IsExpected(ex) && !(ex is System.ComponentModel.Win32Exception))
                    throw;
                var webError = ex as WebException;
                if (webError != null && webError.Response != null)
                    webError.Response.Dispose();
                if (!disposed)
                    SetState(ex is InvalidDataException ? UpdateState.InvalidRelease :
                        ex is WebException || ex is OperationCanceledException ? UpdateState.NetworkError : UpdateState.InstallError);
            }
            finally
            {
                if (!workerStarted)
                    UpdateInstaller.Cleanup(directory);
            }
        }

        private bool RestartIsBlocked()
        {
            Blocker = restartBlocker();
            if (Blocker == null)
                return false;
            SetState(UpdateState.Blocked);
            return true;
        }

        private void SetState(UpdateState state)
        {
            State = state;
            Action changed = Changed;
            if (changed != null)
                changed();
        }

        public void Dispose()
        {
            disposed = true;
            timer.Dispose();
            lifetime.Cancel();
            lifetime.Dispose();
        }
    }

    internal sealed class UpdateRelease
    {
        private const string Product = "str1kzz/not_synapse";
        private const string Releases = "https://github.com/" + Product + "/releases/";
        internal const string Asset = "PeripheralBatteryOverlay.exe";
        internal const string Manifest = "update.json";
        internal const int ManifestLimit = 32 * 1024;
        private const int AssetLimit = 32 * 1024 * 1024;
        internal static readonly Version CurrentVersion = new Version(AppChangelog.CurrentVersion);

        internal readonly Version Version;
        internal readonly string Notes;
        internal readonly byte[] Envelope;
        private readonly string sha256;
        private readonly int size;

        private UpdateRelease(Version version, string notes, byte[] envelope, string hash, int size)
        {
            Version = version;
            Notes = notes;
            Envelope = envelope;
            sha256 = hash;
            this.size = size;
        }

        internal static UpdateRelease Fetch(CancellationToken token)
        {
            // The moving URL can return a cached redirect to a previous release.
            var uri = new Uri(Releases + "latest/download/" + Manifest + "?check=" + Guid.NewGuid().ToString("N"));
            using (var buffer = new MemoryStream())
            {
                Receive(uri, buffer, ManifestLimit, null, token);
                return Parse(buffer.ToArray());
            }
        }

        internal static UpdateRelease Parse(byte[] envelope)
        {
            try
            {
                if (envelope.Length > ManifestLimit)
                    throw new InvalidDataException();
                var signed = ReadDocument<SignedDocument>(envelope);
                if (signed == null || signed.Payload == null || signed.Signature == null)
                    throw new InvalidDataException();
                byte[] payload = Convert.FromBase64String(signed.Payload);
                byte[] signature = Convert.FromBase64String(signed.Signature);
                using (var key = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("release-public-key.xml")))
                using (var rsa = new RSACryptoServiceProvider(new CspParameters(24) { Flags = CspProviderFlags.CreateEphemeralKey }))
                {
                    rsa.FromXmlString(key.ReadToEnd());
                    if (!rsa.VerifyData(payload, CryptoConfig.MapNameToOID("SHA256"), signature))
                        throw new InvalidDataException();
                }
                var data = ReadDocument<ReleaseDocument>(payload);
                Version version;
                if (data == null || data.Product != Product || !System.Version.TryParse(data.Version, out version) ||
                    version.Build < 0 || version.Revision >= 0 || data.Version != version.ToString(3) ||
                    data.Size < 1 || data.Size > AssetLimit || !IsSha256(data.Sha256) ||
                    data.Notes == null || data.Notes.Length > 1200)
                    throw new InvalidDataException();
                return new UpdateRelease(version, data.Notes, envelope, data.Sha256, data.Size);
            }
            catch (Exception ex)
            {
                if (!(ex is ArgumentException || ex is InvalidOperationException || ex is FormatException ||
                    ex is CryptographicException || ex is SerializationException || ex is XmlException))
                    throw;
                throw new InvalidDataException("Invalid signed release manifest.", ex);
            }
        }

        private static T ReadDocument<T>(byte[] bytes) where T : class
        {
            var quotas = new XmlDictionaryReaderQuotas { MaxDepth = 8, MaxStringContentLength = ManifestLimit };
            using (var json = JsonReaderWriterFactory.CreateJsonReader(bytes, quotas))
                return (T)new DataContractJsonSerializer(typeof(T), new DataContractJsonSerializerSettings {
                    MaxItemsInObjectGraph = 32
                }).ReadObject(json);
        }

        internal void Download(string path, IProgress<int> progress, CancellationToken token)
        {
            using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                Receive(new Uri(Releases + "download/v" + Version.ToString(3) + "/" + Asset), output, size, bytes =>
                    progress.Report((int)(bytes * 100L / size)), token);
            progress.Report(100);
            VerifyFile(path);
        }

        internal void VerifyFile(string path)
        {
            using (var input = File.OpenRead(path))
            {
                if (input.Length != size || !String.Equals(Hash(input), sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Invalid release executable.");
            }
        }

        internal static string Hash(Stream input)
        {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(input)).Replace("-", "");
        }

        private static bool IsSha256(string text)
        {
            if (text == null || text.Length != 64)
                return false;
            foreach (char character in text)
                if (!Uri.IsHexDigit(character))
                    return false;
            return true;
        }

        private static void Receive(Uri uri, Stream output, int limit, Action<int> progress, CancellationToken token)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                deadline.CancelAfter(TimeSpan.FromMinutes(2));
                for (int redirect = 0; redirect < 6; redirect++)
                {
                    if (uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort || uri.UserInfo.Length != 0 ||
                        (uri.Host != "github.com" && uri.Host != "release-assets.githubusercontent.com" && uri.Host != "objects.githubusercontent.com"))
                        throw new InvalidDataException("Unexpected update host.");

                    var request = (HttpWebRequest)WebRequest.Create(uri);
                    request.AllowAutoRedirect = false;
                    request.Timeout = 15000;
                    request.ReadWriteTimeout = 15000;
                    request.UserAgent = AppBrand.Name + "/" + AppChangelog.CurrentVersion;
                    request.CachePolicy = new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.NoCacheNoStore);
                    using (deadline.Token.Register(request.Abort))
                    using (var response = (HttpWebResponse)request.GetResponse())
                    {
                        if ((int)response.StatusCode >= 300 && (int)response.StatusCode < 400)
                        {
                            Uri next;
                            if (!Uri.TryCreate(uri, response.Headers[HttpResponseHeader.Location], out next))
                                throw new InvalidDataException("Invalid update redirect.");
                            uri = next;
                            continue;
                        }
                        if (response.StatusCode != HttpStatusCode.OK || response.ContentLength > limit)
                            throw new InvalidDataException("Unexpected download response.");
                        using (Stream input = response.GetResponseStream())
                        {
                            byte[] buffer = new byte[65536];
                            int total = 0;
                            int count;
                            while ((count = input.Read(buffer, 0, buffer.Length)) != 0)
                            {
                                deadline.Token.ThrowIfCancellationRequested();
                                total += count;
                                if (total > limit)
                                    throw new InvalidDataException("Download exceeds its allowed size.");
                                output.Write(buffer, 0, count);
                                if (progress != null)
                                    progress(total);
                            }
                        }
                        return;
                    }
                }
            }
            throw new InvalidDataException("Too many update redirects.");
        }

        internal static bool IsMissing(Exception error)
        {
            var web = error as WebException;
            if (web == null)
                return false;
            using (var response = web.Response as HttpWebResponse)
                return response != null && response.StatusCode == HttpStatusCode.NotFound;
        }

        internal static bool IsExpected(Exception error)
        {
            return error is IOException || error is InvalidDataException || error is UnauthorizedAccessException ||
                error is WebException || error is OperationCanceledException;
        }

        [DataContract]
        private sealed class SignedDocument
        {
            [DataMember(Name = "payload")] public string Payload { get; set; }
            [DataMember(Name = "signature")] public string Signature { get; set; }
        }

        [DataContract]
        private sealed class ReleaseDocument
        {
            [DataMember(Name = "product")] public string Product { get; set; }
            [DataMember(Name = "version")] public string Version { get; set; }
            [DataMember(Name = "sha256")] public string Sha256 { get; set; }
            [DataMember(Name = "size")] public int Size { get; set; }
            [DataMember(Name = "notes")] public string Notes { get; set; }
        }
    }
}
