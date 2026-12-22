using Playnite.SDK;
using SteamCommon.Models;
using SteamKit2;
using SteamKit2.Unified.Internal;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;

namespace SteamCommon
{
    public class SteamService : IDisposable
    {
        private static readonly ILogger logger = LogManager.GetLogger();
        private const int DefaultSteamTimeoutSeconds = 15;
        private readonly object appInfoLock = new object();

        public SteamCallback Callbacks { get; private set; }

        private Dictionary<uint, SteamApps.PICSProductInfoCallback.PICSProductInfo> PICSProductInfo;
        private bool isRunning = false;
        private bool disposed = false;
        private int attemptReconnect = 0;
        private bool loggedOn = false;
        private CallbackManager manager;
        private SteamApps steamApps;
        private SteamClient steamClient;
        private SteamUser steamUser;
        private bool connecting = false;
        public bool connected = false;
        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }
        protected virtual void Dispose(bool disposing)
        {
            if (disposed)
                return;

            if (disposing)
            {
                if (Callbacks != null)
                {
                    Callbacks.OnProgressUpdate -= Callbacks.InvokeProgressUpdate;
                    Callbacks.OnLoggedOn -= Callbacks.InvokeLoggedOn;
                    Callbacks.OnAppCallback -= Callbacks.InvokeAppCallback;
                    Callbacks.OnCancel -= OnCanceled;
                    Callbacks = null;
                }


                if (steamClient != null)
                {
                    steamClient.Disconnect();
                }

                manager = null;
                steamApps = null;
                steamUser = null;
                steamClient = null;
            }

            disposed = true;
        }
        public SteamService()
        {
            Callbacks = new SteamCallback();
            
            steamClient = new SteamClient(System.Net.Sockets.ProtocolType.Udp);
            steamApps = steamClient.GetHandler<SteamApps>();
            steamUser = steamClient.GetHandler<SteamUser>();
            manager = new CallbackManager(steamClient);
            var connectedCallback = manager.Subscribe<SteamClient.ConnectedCallback>(callback =>
            {
                OnConnected(callback);
            });
            var disconnectedCallback = manager.Subscribe<SteamClient.DisconnectedCallback>(callback =>
            {
                OnDisconnected(callback);
            });
            var loggedOnCallback = manager.Subscribe<SteamUser.LoggedOnCallback>(callback =>
            {
                OnLoggedOn(callback);
            });

            Callbacks.OnCancel += OnCanceled;
        }
        public void AnonymousLogin(int timeoutSeconds = DefaultSteamTimeoutSeconds)
        {
            Callbacks.CancelToken.ThrowIfCancellationRequested();
            if (loggedOn)
            {
                return;
            }

            var timeout = TimeSpan.FromSeconds(timeoutSeconds);
            var stopwatch = Stopwatch.StartNew();

            Callbacks.InvokeProgressUpdate(ResourceProvider.GetResource("LOCSEU_SteamConnecting").ToString());
            steamClient.Connect();
            connecting = true;

            while (!connected && stopwatch.Elapsed < timeout)
            {
                RunWaitCallbacks(TimeSpan.FromMilliseconds(200));

                if (!connecting && !connected)
                {
                    Thread.Sleep(TimeSpan.FromMilliseconds(500));
                    steamClient.Connect();
                    connecting = true;
                }
            }

            if (!connected)
            {
                connecting = false;
                logger.Warn($"Steam connection timed out after {timeoutSeconds} seconds.");
                throw new TimeoutException("Unable to connect to Steam.");
            }

            steamUser.LogOnAnonymous();

            Callbacks.InvokeProgressUpdate(ResourceProvider.GetResource("LOCSEU_SteamAnonymousLogging").ToString());
            stopwatch.Restart();
            while (!loggedOn && stopwatch.Elapsed < timeout)
            {
                RunWaitCallbacks(TimeSpan.FromMilliseconds(200));
            }

            if (!loggedOn)
            {
                logger.Warn($"Steam anonymous logon timed out after {timeoutSeconds} seconds.");
                throw new TimeoutException("Unable to logon to Steam anonymously.");
            }
        }
        public PublishedFileDetails GetPublishedFileDetails(ulong publishedfileid)
        {
            if (!loggedOn)
            {
                try
                {
                    AnonymousLogin();
                }
                catch (Exception ex)
                {
                    logger.Warn(ex, "Unable to connect to Steam to get published file details.");
                    return null;
                }
            }

            Callbacks.InvokeProgressUpdate($"{ResourceProvider.GetString("LOCSEU_Downloading")} publisedfileid {publishedfileid}");
            var token = Callbacks.CancelToken;
            try
            {
                var pubFileRequest = new CPublishedFile_GetDetails_Request();
                pubFileRequest.publishedfileids.Add(publishedfileid);
                var service = steamClient.GetHandler<SteamUnifiedMessages>().CreateService<IPublishedFile>();

                var job = service.SendMessage(x => x.GetDetails(pubFileRequest)).ToTask();
                job.Wait(token);

                return job.Result.GetDeserializedResponse<CPublishedFile_GetDetails_Response>()
                          .publishedfiledetails.FirstOrDefault();
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception e)
            {
                logger.Error(e, $"Failed to get details for file {publishedfileid}");
                return null;
            }
        }
        public Dictionary<uint, SteamApps.PICSProductInfoCallback.PICSProductInfo> GetAppInfo(
            IEnumerable<uint> appids, int timeoutSeconds = DefaultSteamTimeoutSeconds)
        {
            lock (appInfoLock)
            {
                if (!loggedOn)
                {
                    AnonymousLogin(timeoutSeconds);
                }

                PICSProductInfo = null;
                var task = manager.Subscribe<SteamApps.PICSProductInfoCallback>(OnPICSProductInfo);

                try
                {
                    steamApps.PICSGetProductInfo(appids, new List<uint>());
                    isRunning = true;
                    WaitForPicsResponse(timeoutSeconds);
                    return PICSProductInfo ?? new Dictionary<uint, SteamApps.PICSProductInfoCallback.PICSProductInfo>();
                }
                finally
                {
                    task.Dispose();
                }
            }
        }
        public Dictionary<uint, SteamApps.PICSProductInfoCallback.PICSProductInfo> GetAppInfo(
            uint appid, int timeoutSeconds = DefaultSteamTimeoutSeconds)
        {
            lock (appInfoLock)
            {
                if (!loggedOn)
                {
                    AnonymousLogin(timeoutSeconds);
                }

                PICSProductInfo = null;
                var task = manager.Subscribe<SteamApps.PICSProductInfoCallback>(callback =>
                {
                    OnPICSProductInfo(callback);
                });

                try
                {
                    steamApps.PICSGetProductInfo(appid, null);
                    isRunning = true;
                    WaitForPicsResponse(timeoutSeconds);
                    return PICSProductInfo ?? new Dictionary<uint, SteamApps.PICSProductInfoCallback.PICSProductInfo>();
                }
                finally
                {
                    task.Dispose();
                }
            }
        }
        private void WaitForPicsResponse(int timeoutSeconds)
        {
            var timeout = TimeSpan.FromSeconds(timeoutSeconds);
            var stopwatch = Stopwatch.StartNew();

            while (isRunning && stopwatch.Elapsed < timeout)
            {
                RunWaitCallbacks(TimeSpan.FromMilliseconds(200));
            }

            if (isRunning)
            {
                isRunning = false;
                logger.Warn($"Steam PICS request timed out after {timeoutSeconds} seconds.");
            }
        }
        private void RunWaitCallbacks(TimeSpan? waitTime = null)
        {
            manager.RunWaitCallbacks(waitTime ?? TimeSpan.FromSeconds(1));
            Callbacks.CancelToken.ThrowIfCancellationRequested();
        }
        private void OnPICSProductInfo(SteamApps.PICSProductInfoCallback callback)
        {
            if (PICSProductInfo == null)
            {
                PICSProductInfo = new Dictionary<uint, SteamApps.PICSProductInfoCallback.PICSProductInfo>();
            }
            foreach (var apps in callback.Apps)
            {
                PICSProductInfo[apps.Key] = apps.Value;
            }
            if (!callback.ResponsePending)
            {
                isRunning = false;
            }
        }
        private void OnConnected(SteamClient.ConnectedCallback callback)
        {
            if (callback.Result != EResult.OK)
            {
                connecting = false;
                return;
            }
            connecting = false;
            connected = true;
        }
        private void OnDisconnected(SteamClient.DisconnectedCallback callback)
        {
            if (attemptReconnect == 2 || callback.UserInitiated)
            {
                return;
            }
            attemptReconnect++;
            for (int i = 3; i >= 0; i--)
            {
                Thread.Sleep(TimeSpan.FromSeconds(1));
            }
            steamClient.Connect();
        }
        private void OnLoggedOn(SteamUser.LoggedOnCallback callback)
        {
            if (callback.Result != EResult.OK)
            {
                return;
            }
            Callbacks.InvokeProgressUpdate(ResourceProvider.GetResource("LOCSEU_SteamLoggedOn").ToString());
            Callbacks.InvokeLoggedOn(true);
            loggedOn = true;
        }
        private void OnCanceled()
        {
            Callbacks.InvokeProgressUpdate("Aborting operation...");
        }
    }
}