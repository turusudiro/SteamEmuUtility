using DownloaderCommon;
using Playnite.SDK.Data;
using SteamCommon.Models;
using System.Collections.Generic;

namespace SteamCommon
{
    public class SteamAppDetails
    {
        private const string apiUrl = "https://store.steampowered.com/api/appdetails?appids=";
        public static AppDetailsInfo GetAppDetailsStore(string appid)
        {
            try
            {
                var response = HttpDownloader.DownloadString($"{apiUrl}{appid}");
                if (!string.IsNullOrEmpty(response)
                    && Serialization.TryFromJson(response, out Dictionary<string, AppDetailsInfo> appresult)
                    && appresult.TryGetValue(appid, out var result))
                {
                    return result;
                }
            }
            catch
            {
                return null;
            }
            return null;
        }
    }
}
