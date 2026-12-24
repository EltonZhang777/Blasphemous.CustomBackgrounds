using System;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace Blasphemous.CustomBackgrounds.Music.Core;

// File IO and content validation run on the worker. The completion callback only enqueues to the main-thread coordinator.
internal sealed class ThreadedMusicAssetLoader : IMusicAssetLoader
{
    public IMusicAssetPreparation BeginLoad(MusicLoadRequest request, Action<MusicLoadAttemptToken, MusicAssetResult> completed)
    {
        if (request == null)
        {
            throw new ArgumentNullException(nameof(request));
        }

        if (completed == null)
        {
            throw new ArgumentNullException(nameof(completed));
        }

        WorkerState state = new WorkerState(request, completed);
        if (!ThreadPool.QueueUserWorkItem(state.Execute))
        {
            MusicAssetResult failure = MusicAssetResult.Failure("asset worker queue rejected the load request.", 0.0);
            completed(new MusicLoadAttemptToken(request.BackgroundId, request.Generation), failure);
        }

        return state;
    }

    private sealed class WorkerState : IMusicAssetPreparation
    {
        private readonly MusicLoadRequest _request;
        private readonly Action<MusicLoadAttemptToken, MusicAssetResult> _completed;
        private int _cancelled;

        public WorkerState(MusicLoadRequest request, Action<MusicLoadAttemptToken, MusicAssetResult> completed)
        {
            _request = request;
            _completed = completed;
        }

        public void Cancel()
        {
            Interlocked.Exchange(ref _cancelled, 1);
        }

        public void Execute(object state)
        {
            Stopwatch stopwatch = Stopwatch.StartNew();
            MusicAssetResult result = null;
            try
            {
                result = Prepare(stopwatch);
            }
            catch (Exception ex)
            {
                if (result != null)
                {
                    result.Dispose();
                    result = null;
                }

                result = MusicAssetResult.Failure("asset preparation failed unexpectedly (" + ex.GetType().Name + "): " + ex.Message, stopwatch.Elapsed.TotalMilliseconds);
            }

            MusicLoadAttemptToken token = new MusicLoadAttemptToken(_request.BackgroundId, _request.Generation);
            try
            {
                _completed(token, result);
            }
            catch
            {
                // A callback failure must not leak a prepared asset or crash the thread pool.
                result.Dispose();
            }
        }

        private MusicAssetResult Prepare(Stopwatch stopwatch)
        {
            MusicDeclarationRegistration registration = _request.Registration;
            if (registration == null || registration.State != MusicDeclarationState.Valid || string.IsNullOrEmpty(registration.FullPath))
            {
                return MusicAssetResult.Failure("music registration has no loadable relative asset.", stopwatch.Elapsed.TotalMilliseconds);
            }

            if (IsCancelled)
            {
                return MusicAssetResult.Failure("asset preparation was cancelled before reading.", stopwatch.Elapsed.TotalMilliseconds);
            }

            byte[] data;
            try
            {
                data = File.ReadAllBytes(registration.FullPath);
            }
            catch (Exception ex)
            {
                return MusicAssetResult.Failure("unable to read '" + registration.NormalizedRelativePath + "' from the registering mod's data directory (" + ex.GetType().Name + "): " + ex.Message, stopwatch.Elapsed.TotalMilliseconds);
            }

            // If cancellation arrives after bytes were read but before an asset exists, no native ownership was established.
            if (IsCancelled)
            {
                return MusicAssetResult.Failure("asset preparation was cancelled before validation completed.", stopwatch.Elapsed.TotalMilliseconds);
            }

            MusicMediaInfo mediaInfo;
            string validationError;
            if (!MusicMediaValidator.TryValidate(registration.Format, data, out mediaInfo, out validationError))
            {
                return MusicAssetResult.Failure("invalid " + registration.Format.ToString().ToUpperInvariant() + " asset '" + registration.NormalizedRelativePath + "': " + validationError, stopwatch.Elapsed.TotalMilliseconds);
            }

            PreparedMusicAsset asset = new PreparedMusicAsset(data, mediaInfo);
            // Once the asset exists it is always delivered, even if cancellation raced us.
            // The coordinator owns disposal of a stale or rejected result.
            return MusicAssetResult.Success(asset, stopwatch.Elapsed.TotalMilliseconds);
        }

        private bool IsCancelled
        {
            get { return Thread.VolatileRead(ref _cancelled) != 0; }
        }
    }
}
