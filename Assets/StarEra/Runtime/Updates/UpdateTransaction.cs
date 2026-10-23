using System;
using System.IO;
using System.Diagnostics;
using System.Threading;
namespace StarEra.Updates
{
    public sealed class UpdateSelection
    {
        public string Id { get; }
        public string Script { get; }
        public int Sequence { get; }
        public string Failure { get; }
        public string ContentDirectory { get; }
        public string Resources { get; }
        public UpdateSelection(string id, string script, int sequence, string failure = null, string contentDirectory = null, string resources = null)
        { Id = id; Script = script; Sequence = sequence; Failure = failure; ContentDirectory = contentDirectory; Resources = resources; }
    }
    public sealed class UpdateTransaction : IDisposable
    {
        private readonly string root;
        private readonly Func<string, SignedUpdatePackage> read;
        private readonly Action<string> preflight, checkpoint;
        private readonly int timeout;
        private readonly bool deferConfirmation;
        private readonly string builtinResources;
        private FileStream retained;
        private bool disposed;
        public UpdateTransaction(string root, Func<string, SignedUpdatePackage> read, Action<string> preflight,
            Action<string> checkpoint = null, int lockTimeoutMilliseconds = 5000, bool deferConfirmation = false, string builtinResources = null)
        {
            this.root = Path.GetFullPath(root ?? throw new ArgumentNullException(nameof(root)));
            this.read = read ?? throw new ArgumentNullException(nameof(read));
            this.preflight = preflight ?? throw new ArgumentNullException(nameof(preflight));
            this.checkpoint = checkpoint ?? (_ => { });
            if (lockTimeoutMilliseconds < 1 || lockTimeoutMilliseconds > 5000) throw new ArgumentOutOfRangeException(nameof(lockTimeoutMilliseconds));
            timeout = lockTimeoutMilliseconds;
            this.deferConfirmation = deferConfirmation; this.builtinResources = builtinResources;
        }
        public UpdateSelection Select(string builtin)
        {
            if (string.IsNullOrWhiteSpace(builtin)) throw new ArgumentException("Built-in script is required.", nameof(builtin));
            if (disposed) throw new ObjectDisposedException(nameof(UpdateTransaction));
            if (retained != null) throw new InvalidOperationException("Confirm or reject the pending selection first.");
            UpdateFiles.RequirePath(root); Directory.CreateDirectory(root);
            var held = Lock();
            try
            {
            string statePath = Path.Combine(root, "state.txt"), packages = Path.Combine(root, "packages");
            UpdateFiles.RequirePath(packages); Directory.CreateDirectory(packages);
            var state = new UpdateState(); string failure = null;
            try { if (File.Exists(statePath)) state = UpdateState.Parse(UpdateFiles.ReadState(statePath)); }
            catch (Exception e) when (Recoverable(e)) { failure = "State: " + e.GetType().Name; }
            if (state.Pending)
            {
                state.Rejected = state.Active; state.Active = state.Previous; state.Pending = false;
                UpdateFiles.WriteState(statePath, state.Encode());
            }
            UpdateSelection current = null;
            foreach (string id in new[] { state.Active, state.Previous, "builtin" })
            {
                try
                {
                    var package = id == "builtin" ? null : read(UpdatePackagePath.Get(packages, id));
                    if (package != null && package.Id != id) throw new IOException("Stored identity differs.");
                    string script = package?.Script ?? builtin; preflight(script);
                    current = new UpdateSelection(id, script, package?.Manifest.Sequence ?? 0, null, package?.ContentDirectory,
                        package?.Manifest.Resources ?? builtinResources); break;
                }
                catch (Exception e) when (Recoverable(e)) { failure = "Fallback: " + e.GetType().Name; }
            }
            if (current == null) throw new InvalidOperationException("No compatible healthy script can start.");
            state.Active = current.Id;
            string incoming = Path.Combine(root, "incoming"), staging = Path.Combine(root, "staging");
            UpdateFiles.DeleteOwned(staging);
            if (Directory.Exists(incoming))
            {
                string candidateId = null;
                try
                {
                    var candidate = read(incoming); candidateId = candidate.Id;
                    if (candidate.Manifest.Sequence > state.Confirmed && candidate.Id != state.Rejected)
                    {
                        UpdateFiles.CopyPackage(incoming, staging);
                        candidate = read(staging);
                        if (candidate.Id != candidateId) throw new IOException("Candidate changed during staging.");
                        checkpoint("staged");
                        string archived = UpdatePackagePath.Get(packages, candidate.Id);
                        if (!Directory.Exists(archived)) Directory.Move(staging, archived);
                        else if (read(archived).Id != candidate.Id) throw new IOException("Archived package differs.");
                        candidate = read(archived);
                        checkpoint("archived");
                        var pending = new UpdateState { Active = candidate.Id, Previous = current.Id,
                            Confirmed = state.Confirmed, Pending = true, Rejected = state.Rejected };
                        UpdateFiles.WriteState(statePath, pending.Encode()); checkpoint("pending");
                        preflight(candidate.Script); checkpoint("confirmed");
                        pending.Pending = deferConfirmation;
                        if (!deferConfirmation) pending.Confirmed = candidate.Manifest.Sequence;
                        UpdateFiles.WriteState(statePath, pending.Encode()); state = pending;
                        current = new UpdateSelection(candidate.Id, candidate.Script, candidate.Manifest.Sequence, null,
                            candidate.ContentDirectory, candidate.Manifest.Resources);
                    }
                }
                catch (Exception e) when (Recoverable(e))
                {
                    failure = "Candidate: " + e.GetType().Name;
                    state.Rejected = candidateId ?? state.Rejected; state.Pending = false;
                    UpdateFiles.WriteState(statePath, state.Encode());
                }
                finally { UpdateFiles.DeleteOwned(staging); }
            }
            foreach (string path in Directory.GetDirectories(packages))
            {
                string id = UpdatePackagePath.Decode(Path.GetFileName(path));
                if (id != null && id != state.Active && id != state.Previous)
                    try { UpdateFiles.DeleteOwned(path); } catch (IOException) { /* Retry owned cleanup next launch. */ }
            }
            if (deferConfirmation && state.Pending) retained = held;
            return new UpdateSelection(current.Id, current.Script, current.Sequence, failure, current.ContentDirectory, current.Resources);
            }
            finally { if (!ReferenceEquals(retained, held)) held.Dispose(); }
        }
        public void Confirm(string id)
        {
            if (id == "builtin") return;
            using var held = TakeLock(); string path = Path.Combine(root, "state.txt");
            var state = UpdateState.Parse(UpdateFiles.ReadState(path));
            if (state.Active != id) throw new InvalidOperationException("Selection changed before confirmation.");
            if (!state.Pending) return;
            var package = read(UpdatePackagePath.Get(Path.Combine(root, "packages"), id));
            if (package.Id != id) throw new IOException("Selected package changed.");
            state.Pending = false; state.Confirmed = Math.Max(state.Confirmed, package.Manifest.Sequence);
            UpdateFiles.WriteState(path, state.Encode());
        }
        public void Reject(string id)
        {
            if (id == "builtin") throw new InvalidOperationException("Built-in content failed startup.");
            using var held = TakeLock(); string path = Path.Combine(root, "state.txt");
            var state = UpdateState.Parse(UpdateFiles.ReadState(path));
            if (state.Active != id) throw new InvalidOperationException("Cannot reject a different selection.");
            state.Rejected = id; state.Active = state.Previous; state.Previous = "builtin"; state.Pending = false;
            UpdateFiles.WriteState(path, state.Encode());
        }
        private FileStream Lock()
        {
            string path = Path.Combine(root, "startup.lock"); UpdateFiles.RequirePath(path);
            var clock = Stopwatch.StartNew();
            while (true)
            {
                try { return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
                catch (IOException) { if (clock.ElapsedMilliseconds >= timeout) throw; Thread.Sleep(10); }
            }
        }
        private FileStream TakeLock()
        {
            if (disposed) throw new ObjectDisposedException(nameof(UpdateTransaction));
            var held = retained; retained = null; return held ?? Lock();
        }
        public void Dispose() { if (disposed) return; disposed = true; retained?.Dispose(); retained = null; }
        private static bool Recoverable(Exception error) => error is IOException || error is UnauthorizedAccessException
            || error is FormatException || error is ArgumentException || error is InvalidOperationException
            || error is System.Security.Cryptography.CryptographicException;
    }
}
