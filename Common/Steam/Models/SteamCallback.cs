using System;
using System.Threading;

namespace SteamCommon.Models
{
    public partial class SteamCallback
    {
        public CancellationToken CancelToken { get; private set; }
        public event Action<bool> OnLoggedOn;
        public event Action<string> OnProgressUpdate;
        public event Action<App> OnAppCallback;
        public event Action OnCancel;

        public void InvokeLoggedOn(bool state)
        {
            OnLoggedOn?.Invoke(state);
        }

        public void InvokeProgressUpdate(string message)
        {
            OnProgressUpdate?.Invoke(message);
        }

        public void InvokeAppCallback(App data)
        {
            OnAppCallback?.Invoke(data);
        }

        public void InvokeCancel()
        {
            OnCancel?.Invoke();
        }

        public void SetCancelToken(CancellationToken token)
        {
            CancelToken = token;
        }
    }
}
