using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Velopack;
using Velopack.Sources;
using Wpf.Ui;
using Wpf.Ui.Controls;

using Aquila.Models;

namespace Aquila.Services
{
    public sealed class UpdateService
    {
        private const string DefaultStatusMessage = "Check manually for new Aquila releases.";
        private readonly GithubSource _source;
        private readonly SemaphoreSlim _checkLock = new(1, 1);

        /// <summary>Every failure is logged as well as shown. The status text reaches only somebody who opens
        /// Settings, and the startup check runs in the tray, so a check that failed there left no trace.</summary>
        private readonly ILogger<UpdateService> _logger;

        public UpdateService(IConfiguration configuration, ILogger<UpdateService> logger)
        {
            _logger = logger;
            var url = configuration["Velopack:UpdateUrl"] ?? "https://github.com/JoaoCrv/Aquila";
            _source = new GithubSource(url, null, false);
        }

        public event Action? StatusChanged;

        public bool IsUpdateAvailable { get; private set; }

        /// <summary>
        /// What KIND of thing the status is saying, so the UI can colour it without reading the sentence.
        ///
        /// Classified where it is written rather than matched on the text afterwards: the writer is the
        /// only one who knows, and matching strings breaks the first time somebody rewords one.
        /// </summary>
        public StatusKind StatusKind { get; private set; } = StatusKind.Plain;
        public string StatusMessage { get; private set; } = DefaultStatusMessage;
        public UpdateInfo? PendingUpdateInfo { get; private set; }

        /// <summary>
        /// Checks on startup and tells the user if there's an update. Which channel it uses depends on
        /// whether the window is actually on screen: Aquila normally starts minimized to the tray (and is
        /// hidden entirely in dashboard mode), so a snackbar drawn inside the main window would be shown to
        /// nobody — which is exactly what used to happen.
        ///
        /// The notice is raised as well, and always, whichever channel announced it. Announcing and
        /// recording are different jobs: a balloon or a snackbar says "this just happened" and is gone
        /// seconds later, which is right for an announcement and useless as a record. Aquila starts in the
        /// tray, so the most likely reader of an update notice is somebody who was not at the machine —
        /// and until now the notice was simply spent on an empty room.
        /// </summary>
        public async Task CheckForUpdatesSilentlyAndNotifyAsync(
            ISnackbarService? snackbarService, ITrayNotifier? trayNotifier = null, TimeSpan? delay = null,
            NoticeService? notices = null)
        {
            try
            {
                if (delay is { } startupDelay && startupDelay > TimeSpan.Zero)
                    await Task.Delay(startupDelay);

                var checkResult = await CheckForUpdatesAsync(silent: true);

                if (!checkResult.IsSuccess || !checkResult.IsUpdateAvailable)
                    return;

                const string title = "Update available";
                const string message = "A new Aquila version is ready to install.";

                // A nudge rather than good news: nothing has gone right, there is something to do. Which
                // is exactly the sort of judgement only the writer can make, and why StatusKind is set
                // where a message is written instead of being guessed from its words.
                notices?.Raise(title, message, Models.StatusKind.Plain);

                // In-window while it's on screen, tray notification otherwise — never both, so the user
                // isn't told twice.
                if (trayNotifier is { IsWindowVisible: false })
                {
                    // Clicked, it goes straight to where the update is installed, not to the dashboard.
                    trayNotifier.Notify(title, message, trayNotifier.ShowUpdates);
                    return;
                }

                snackbarService?.Show(
                    title, message,
                    ControlAppearance.Info,
                    new SymbolIcon { Symbol = SymbolRegular.Info24 },
                    TimeSpan.FromSeconds(8));
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Startup update check failed");
            }
        }

        /// <summary>
        /// Walks the user through an update: one question, then the download and the restart.
        ///
        /// It used to ask again once the download was done, and the second question was the first one
        /// repeated — "download and restart now?" had already been answered. A "not now" to it bought
        /// nothing either: the package stays, and Velopack applies it by itself at the next start (verified
        /// 2026-10-14, 2.2.2 → 2.2.3 through exactly that path).
        ///
        /// The dialogs are part of the flow rather than handed in. They were callbacks, and both callers
        /// passed the same two — except that the tray passed only the question, so an update that failed
        /// to download from the tray failed in silence while the Settings page said so. One flow, so one
        /// set of dialogs, and no caller can leave half of it out.
        /// </summary>
        public async Task RunUserInitiatedUpdateAsync()
        {
            SetStatus("Checking for updates...");

            var checkResult = await CheckForUpdatesAsync();
            if (!checkResult.IsSuccess)
            {
                await Tell(checkResult.Message);
                return;
            }

            if (!checkResult.IsUpdateAvailable || checkResult.UpdateInfo is null)
                return;

            var installNow = await Dialogs.Ask(
                DialogTitle,
                $"Aquila {checkResult.UpdateInfo.TargetFullRelease.Version} is available. It will be downloaded, "
                + "and Aquila will restart to install it.",
                yes: "Update now",
                no: "Not now");

            if (!installNow)
            {
                SetStatus("Update available, but installation was cancelled.", StatusKind.Caution);
                return;
            }

            SetStatus("Downloading update...");

            var downloadResult = await DownloadUpdateAsync(checkResult.UpdateInfo);
            if (!downloadResult.IsSuccess || downloadResult.UpdateInfo is null)
            {
                await Tell(downloadResult.Message);
                return;
            }

            SetStatus("Restarting to apply the update...");
            ApplyUpdatesAndRestart(downloadResult.UpdateInfo);
        }

        private const string DialogTitle = "Aquila Update";

        /// <summary>A warning and a failure are told alike. The kit's message box takes no icon, and the
        /// loss is small: somebody being told that a download failed reads the same sentence either way,
        /// and it already says which it is. That is also why there is no prompt kind any more — an
        /// UpdatePromptRequest carried one to the callers, and none of them ever read it.</summary>
        private static Task Tell(string message) =>
            Dialogs.Tell(DialogTitle, message);

        public async Task<UpdateCheckResult> CheckForUpdatesAsync(bool silent = false)
        {
            await _checkLock.WaitAsync();

            try
            {
                var manager = new UpdateManager(_source);
                var updateInfo = await manager.CheckForUpdatesAsync();

                if (updateInfo is null)
                {
                    IsUpdateAvailable = false;
                    PendingUpdateInfo = null;
                    SetStatus("You're already on the latest version.", StatusKind.Good);

                    return UpdateCheckResult.UpToDate(StatusMessage);
                }

                IsUpdateAvailable = true;
                PendingUpdateInfo = updateInfo;
                SetStatus("Update available. Open Settings to download and install it.", StatusKind.Caution);

                return UpdateCheckResult.Available(StatusMessage, updateInfo);
            }
            catch (Exception ex)
            {
                // A build run from Visual Studio is not installed, so it fails here at every start: not worth a warning.
                if (ex is not Velopack.Exceptions.NotInstalledException)
                    _logger.LogWarning(ex, "Update check failed");
                IsUpdateAvailable = false;
                PendingUpdateInfo = null;
                SetStatus(silent
                    ? "Automatic update check unavailable. You can still check manually in Settings."
                    : $"Unable to check for updates right now. {ex.Message}");

                return UpdateCheckResult.Failed(StatusMessage);
            }
            finally
            {
                _checkLock.Release();
            }
        }

        public async Task<UpdateDownloadResult> DownloadUpdateAsync(UpdateInfo? updateInfo = null)
        {
            var targetUpdate = updateInfo ?? PendingUpdateInfo;

            if (targetUpdate is null)
                return UpdateDownloadResult.Failed("No pending update is available to download.");

            try
            {
                var manager = new UpdateManager(_source);
                await manager.DownloadUpdatesAsync(targetUpdate);

                SetStatus("Update downloaded successfully. Restart Aquila to apply it.", StatusKind.Good);
                return UpdateDownloadResult.Success("Update downloaded successfully.", targetUpdate);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Update download failed");
                SetStatus($"The update download failed. {ex.Message}", StatusKind.Bad);
                return UpdateDownloadResult.Failed(StatusMessage);
            }
        }

        public void ApplyUpdatesAndRestart(UpdateInfo updateInfo)
        {
            var manager = new UpdateManager(_source);
            manager.ApplyUpdatesAndRestart(updateInfo);
        }

        private void SetStatus(string message, StatusKind kind = StatusKind.Plain)
        {
            StatusMessage = message;
            StatusKind = kind;
            StatusChanged?.Invoke();
        }
    }

    public sealed record UpdateCheckResult(bool IsSuccess, bool IsUpdateAvailable, string Message, UpdateInfo? UpdateInfo = null)
    {
        public static UpdateCheckResult UpToDate(string message) => new(true, false, message);
        public static UpdateCheckResult Available(string message, UpdateInfo updateInfo) => new(true, true, message, updateInfo);
        public static UpdateCheckResult Failed(string message) => new(false, false, message);
    }

    public sealed record UpdateDownloadResult(bool IsSuccess, string Message, UpdateInfo? UpdateInfo = null)
    {
        public static UpdateDownloadResult Success(string message, UpdateInfo updateInfo) => new(true, message, updateInfo);
        public static UpdateDownloadResult Failed(string message) => new(false, message);
    }
}
