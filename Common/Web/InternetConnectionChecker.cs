using System.Net;

namespace InternetCommon
{
    public class Internet
    {
        private const int TimeoutMilliseconds = 5000;
        private static readonly string[] TestUrls =
        {
            "https://store.steampowered.com",
            "https://api.steamcmd.net",
            "https://api.steampowered.com"
        };

        public static bool IsInternetAvailable()
        {
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            }
            catch
            {
            }
            foreach (var url in TestUrls)
            {
                if (CanReach(url))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool CanReach(string url)
        {
            try
            {
                var request = (HttpWebRequest)WebRequest.Create(url);
                request.Method = "GET";
                request.Timeout = TimeoutMilliseconds;
                request.ReadWriteTimeout = TimeoutMilliseconds;
                request.AllowAutoRedirect = true;
                request.UserAgent = "Playnite 10";
                using (var response = (HttpWebResponse)request.GetResponse())
                {
                    return true;
                }
            }
            catch (WebException ex)
            {
                // Any HTTP response, even an error status, means the network is reachable
                if (ex.Response != null)
                {
                    ex.Response.Dispose();
                    return true;
                }
                return false;
            }
            catch
            {
                return false;
            }
        }
    }
}
