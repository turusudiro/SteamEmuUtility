using DownloaderCommon;
using Playnite.SDK;
using Playnite.SDK.Data;
using SteamCommon.Models;
using System;
using System.Collections.Generic;
using System.Linq;

namespace SteamCommon
{
    public class SteamCMDApi
    {
        private static readonly ILogger logger = LogManager.GetLogger();
        private const string Uri = "https://api.steamcmd.net/v1/info/";
        public static App GetAppInfo(string appid)
        {
            try
            {
                var response = HttpDownloader.DownloadString(Uri + appid);
                if (string.IsNullOrEmpty(response))
                {
                    return null;
                }

                var parseJson = Serialization.TryFromJson(response, out SteamCMDApiJson steamCMDApijson);
                if (!parseJson
                    || steamCMDApijson == null
                    || steamCMDApijson.Status != "success"
                    || steamCMDApijson.Data == null
                    || !steamCMDApijson.Data.TryGetValue(appid, out var info)
                    || info == null)
                {
                    return null;
                }

                var app = new App()
                {
                    Appid = uint.TryParse(info.Appid, out uint result) ? result : uint.TryParse(appid, out uint fallbackAppid) ? fallbackAppid : 0,
                    Branches = Enumerable.Empty<Branches>(),
                    BuildID = 0,
                    Name = string.Empty,
                    DLC = new List<uint>(),
                    SupportedLanguages = new List<string>(),
                    Depots = new Dictionary<uint, Depots>(),
                    SteamControllerConfigDetails = new Dictionary<uint, Controller> { },
                    SteamControllerTouchConfigDetails = new Dictionary<uint, Controller> { },
                    Launch = new List<Launch>(),
                    InstallSize = "0"
                };
                var dlc = new List<uint>();

                if (info.Common != null)
                {
                    app.Name = string.IsNullOrEmpty(info.Common.Name) ? string.Empty : info.Common.Name;

                    if (!string.IsNullOrEmpty(info.Common.SmallCapsuleImage?.English))
                    {
                        app.SmallCapsuleImage = new Language() { English = info.Common.SmallCapsuleImage.English };
                    }

                    app.SupportedLanguages = info.Common.SupportedLanguages == null ? new List<string>() : info.Common.SupportedLanguages.Select(x => x.Key).ToList();

                    app.ControllerSupport = !string.IsNullOrEmpty(info.Common.ControllerSupport);
                }

                if (info.Config != null)
                {
                    app.Installdir = !string.IsNullOrEmpty(info.Config.InstallDir) ? info.Config.InstallDir : string.Empty;
                    if (info.Config.Launch != null)
                    {
                        app.Launch = info.Config.Launch
                            .Where(x => x.Value != null)
                            .Select(x => new Launch()
                            {
                                Executable = x.Value?.Executable ?? string.Empty,
                                OSList = string.IsNullOrEmpty(x.Value?.Config?.OS_List) ? string.Empty : x.Value.Config.OS_List
                            }).ToList();
                    }
                    if (info.Config.SteamControllerConfigDetails != null)
                    {
                        app.SteamControllerConfigDetails = new Dictionary<uint, Controller>();
                        foreach (var x in info.Config.SteamControllerConfigDetails)
                        {
                            if (uint.TryParse(x.Key, out uint id) && x.Value != null)
                            {
                                app.SteamControllerConfigDetails[id] = new Controller()
                                {
                                    ControllerType = x.Value.ControllerType ?? string.Empty,
                                    EnabledBranches = x.Value.EnabledBranches ?? string.Empty
                                };
                            }
                        }
                    }
                    if (info.Config.SteamControllerTouchConfigDetails != null)
                    {
                        app.SteamControllerTouchConfigDetails = new Dictionary<uint, Controller>();
                        foreach (var x in info.Config.SteamControllerTouchConfigDetails)
                        {
                            if (uint.TryParse(x.Key, out uint id) && x.Value != null)
                            {
                                app.SteamControllerTouchConfigDetails[id] = new Controller()
                                {
                                    ControllerType = x.Value.ControllerType ?? string.Empty,
                                    EnabledBranches = x.Value.EnabledBranches ?? string.Empty
                                };
                            }
                        }
                    }
                }

                var depotsInfo = info.Depots;
                if (depotsInfo != null)
                {
                    if (depotsInfo.Branches != null && depotsInfo.Branches.Any())
                    {
                        var branches = new List<Branches>();
                        foreach (var branch in depotsInfo.Branches)
                        {
                            var branchValue = branch.Value;
                            var branchinfo = new Branches()
                            {
                                Name = branch.Key,
                                Description = string.Empty,
                                Protected = false,
                                BuildID = 0,
                                TimeUpdated = (int)DateTimeOffset.UtcNow.ToUnixTimeSeconds()
                            };

                            if (!string.IsNullOrEmpty(branchValue?.Description))
                            {
                                branchinfo.Description = branchValue.Description;
                            }

                            if (!string.IsNullOrEmpty(branchValue?.PwdRequired))
                            {
                                branchinfo.Protected = int.TryParse(branchValue.PwdRequired, out int value) && (value == 1 ? true : false);
                            }

                            if (!string.IsNullOrEmpty(branchValue?.BuildID))
                            {
                                branchinfo.BuildID = uint.TryParse(branchValue.BuildID, out uint buildId) ? buildId : 0;
                            }

                            if (!string.IsNullOrEmpty(branchValue?.TimeUpdated))
                            {
                                branchinfo.TimeUpdated = int.TryParse(branchValue.TimeUpdated, out int timeUpdated) ? timeUpdated : branchinfo.TimeUpdated;
                            }

                            branches.Add(branchinfo);

                            app.Branches = branches;
                        }

                        if (app.Branches.Any(x => x.Name.Equals("public")))
                        {
                            app.BuildID = app.Branches.FirstOrDefault(x => x.Name.Equals("public")).BuildID;
                        }
                    }
                    long sizeTotal = 0;
                    if (depotsInfo.Depots != null)
                    {
                        foreach (var item in depotsInfo.Depots)
                        {
                            if (item.Value == null)
                            {
                                continue;
                            }
                            if (!app.Depots.ContainsKey(item.Key))
                            {
                                app.Depots[item.Key] = new Depots();
                            }
                            var depot = app.Depots[item.Key];
                            if (int.TryParse(item.Value.dlcappid, out var dlcappid))
                            {
                                depot.DlcAppID = dlcappid;
                            }
                            if (int.TryParse(item.Value.sharedinstall, out var sharedinstall))
                            {
                                depot.SharedInstall = sharedinstall == 1;
                            }
                            if (int.TryParse(item.Value.depotfromapp, out var depotfromapp))
                            {
                                depot.DepotFromApp = depotfromapp;
                            }
                            var manifests = item.Value.Manifests;
                            var oslist = item.Value.Config?.oslist ?? string.Empty;
                            if (manifests != null && manifests.Any() && !oslist.Contains("linux") && !oslist.Contains("macos"))
                            {
                                if (manifests.TryGetValue("public", out var publicManifest) && publicManifest != null)
                                {
                                    if (!string.IsNullOrEmpty(publicManifest.gid))
                                    {
                                        depot.Manifest = publicManifest.gid;
                                    }
                                    if (!string.IsNullOrEmpty(publicManifest.size))
                                    {
                                        depot.Size = publicManifest.size;
                                        if (long.TryParse(depot.Size, out long value))
                                        {
                                            sizeTotal += value;
                                        }
                                    }
                                }
                            }
                        }
                    }
                    app.InstallSize = sizeTotal.ToString();
                    if (depotsInfo.Depots != null && depotsInfo.Depots.Values.Any(x => x != null && !string.IsNullOrEmpty(x.dlcappid)))
                    {
                        dlc.AddMissing(depotsInfo.Depots.Values.Where(x => x != null && uint.TryParse(x.dlcappid, out uint _)).Select(x => uint.Parse(x.dlcappid)).ToList());
                    }
                }

                if (info.Extended != null)
                {
                    dlc.AddMissing(string.IsNullOrEmpty(info.Extended.ListOfDLC) ? null : info.Extended.ListOfDLC.Split(',').Where(x => uint.TryParse(x, out uint _)).Select(x => uint.Parse(x)).ToList());
                }

                if (info.Ufs != null)
                {
                    app.CloudSaveAvailable = true;
                    if (info.Ufs.SaveFiles != null)
                    {
                        app.CloudSaveConfigured = true;
                    }
                }

                app.DLC = dlc;
                return app;
            }
            catch (Exception ex)
            {
                logger.Warn(ex, $"Failed to get app info for {appid} from steamcmd.net.");
                return null;
            }
        }
    }
}
