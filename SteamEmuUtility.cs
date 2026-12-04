using DlcManagerCommon;
using GoldbergCommon;
using GreenLumaCommon;
using Playnite.SDK;
using Playnite.SDK.Data;
using Playnite.SDK.Events;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;
using PlayniteCommon;
using PluginsCommon;
using ProcessCommon;
using SteamCommon;
using SteamEmuUtility.Controller;
using SteamEmuUtility.ViewModels;
using SteamEmuUtility.ViewModels.Goldberg;
using SteamEmuUtility.Views;
using SteamEmuUtility.Views.Goldberg;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using static GreenLumaCommon.GreenLuma;

namespace SteamEmuUtility
{
    public class AlwaysGbeState
    {
        public bool IncludeLibraryPluginAction { get; set; }
        public List<bool> GameActionsIsPlayAction { get; set; }

        public AlwaysGbeState()
        {
            GameActionsIsPlayAction = new List<bool>();
        }
    }

    public class SteamEmuUtility : GenericPlugin
    {
        private static readonly ILogger logger = LogManager.GetLogger();
        private SteamEmuUtilitySettingsViewModel settings { get; set; }
        private Task cleanGLTask;

        public override Guid Id { get; } = Guid.Parse("a237961d-d688-4be9-9576-fb635547f854");

        public SteamEmuUtility(IPlayniteAPI api) : base(api)
        {
            const string uriString = "pack://application:,,,/SteamEmuUtility;component/Resources.xaml";
            bool alreadyLoaded = Application.Current.Resources.MergedDictionaries
                .Any(d => d.Source?.OriginalString == uriString);

            if (!alreadyLoaded)
            {
                Application.Current.Resources.MergedDictionaries.Add(
                    new ResourceDictionary { Source = new Uri(uriString, UriKind.Absolute) });
            }

            settings = new SteamEmuUtilitySettingsViewModel(this);

            Properties = new GenericPluginProperties
            {
                HasSettings = true
            };
        }

        private string AlwaysGbeStatePath => Path.Combine(GetPluginUserDataPath(), "AlwaysGbe.json");

        private Dictionary<string, AlwaysGbeState> LoadAlwaysGbeStates()
        {
            string path = AlwaysGbeStatePath;
            if (!FileSystem.FileExists(path))
            {
                return new Dictionary<string, AlwaysGbeState>();
            }

            try
            {
                return Serialization.FromJsonFile<Dictionary<string, AlwaysGbeState>>(path)
                    ?? new Dictionary<string, AlwaysGbeState>();
            }
            catch
            {
                return new Dictionary<string, AlwaysGbeState>();
            }
        }

        private void SaveAlwaysGbeStates(Dictionary<string, AlwaysGbeState> states)
        {
            FileSystem.WriteStringToFileSafe(AlwaysGbeStatePath, Serialization.ToJson(states, true));
        }

        private void SuppressDefaultPlayActions(Game game)
        {
            game.IncludeLibraryPluginAction = false;

            if (game.GameActions != null)
            {
                foreach (var action in game.GameActions)
                {
                    action.IsPlayAction = false;
                }
            }
        }

        private void SetAlwaysGbe(IEnumerable<Game> games, bool enable)
        {
            var gameList = games.ToList();
            var states = LoadAlwaysGbeStates();

            foreach (var game in gameList)
            {
                string key = game.Id.ToString();

                if (enable)
                {
                    if (!states.ContainsKey(key))
                    {
                        states[key] = new AlwaysGbeState
                        {
                            IncludeLibraryPluginAction = game.IncludeLibraryPluginAction,
                            GameActionsIsPlayAction = game.GameActions == null
                                ? new List<bool>()
                                : game.GameActions.Select(a => a.IsPlayAction).ToList()
                        };
                    }

                    Goldberg.AddGoldbergFeature(new List<Game> { game }, PlayniteApi);
                    PlayniteUtilities.AddFeatures(new List<Game> { game }, Goldberg.AlwaysFeature(PlayniteApi));
                    SuppressDefaultPlayActions(game);
                    PlayniteApi.Database.Games.Update(game);
                }
                else
                {
                    AlwaysGbeState state;
                    if (states.TryGetValue(key, out state))
                    {
                        game.IncludeLibraryPluginAction = state.IncludeLibraryPluginAction;
                        if (game.GameActions != null)
                        {
                            for (int i = 0; i < game.GameActions.Count && i < state.GameActionsIsPlayAction.Count; i++)
                            {
                                game.GameActions[i].IsPlayAction = state.GameActionsIsPlayAction[i];
                            }
                        }
                        states.Remove(key);
                    }

                    PlayniteUtilities.RemoveFeatures(new List<Game> { game }, Goldberg.AlwaysFeature(PlayniteApi));
                    PlayniteApi.Database.Games.Update(game);
                }
            }

            SaveAlwaysGbeStates(states);
        }

        private GameMenuItem GetAlwaysGbeMenuItem(IEnumerable<Game> games)
        {
            var gameList = games.ToList();
            bool allAlways = gameList.Count > 0
                && gameList.All(g => PlayniteUtilities.HasFeature(g, Goldberg.AlwaysGbeFeature));

            return new GameMenuItem
            {
                Icon = allAlways ? "SEU_DisallowIco" : "SEU_CheckIco",
                Description = ResourceProvider.GetString(
                    allAlways ? "LOCSEU_DisableAlwaysRunWithGbe" : "LOCSEU_AlwaysRunWithGbe"),
                MenuSection = "Goldberg",
                Action = (a) =>
                {
                    SetAlwaysGbe(gameList, !allAlways);
                    string resource = allAlways
                        ? "LOCSEU_AlwaysGbeDisabled"
                        : "LOCSEU_AlwaysGbeEnabled";
                    PlayniteApi.Dialogs.ShowMessage(
                        string.Format(ResourceProvider.GetString(resource), gameList.Count),
                        "Steam Emu Utility");
                }
            };
        }

        public override IEnumerable<PlayController> GetPlayActions(GetPlayActionsArgs args)
        {
            Game game = args.Game;

            if (PlayniteUtilities.HasFeature(game, Goldberg.AlwaysGbeFeature))
            {
                SuppressDefaultPlayActions(game);
            }

            bool isGameSteamGameOrHasGoldbergFeature = Steam.IsGameSteamGameOrHasGoldbergFeature(game);

            bool goldberg = PlayniteUtilities.HasFeature(game, Goldberg.GoldbergFeature);
            bool greenLumaStealth = PlayniteUtilities.HasFeature(game, StealthModeFeature);
            bool greenLumaFamily = PlayniteUtilities.HasFeature(game, FamilySharingModeFeatuere);
            bool greenLumaNormal = PlayniteUtilities.HasFeature(game, NormalModeFeature);
            bool hasGreenLumaFeature = greenLumaNormal || greenLumaStealth || greenLumaFamily;

            if (isGameSteamGameOrHasGoldbergFeature && goldberg && !hasGreenLumaFeature)
            {
                if (game.IncludeLibraryPluginAction && settings.Settings.GoldbergOverride)
                {
                    game.IncludeLibraryPluginAction = false;
                }
                yield return new GoldBergController(args.Game, PlayniteApi, settings.Settings, GetPluginUserDataPath());
            }
        }
        public override IEnumerable<MainMenuItem> GetMainMenuItems(GetMainMenuItemsArgs args)
        {
            yield return new MainMenuItem
            {
                Icon = "SEU_Unlock",
                Description = ResourceProvider.GetString("LOCSEU_MenuUnlockAll"),
                MenuSection = "@Steam Emu Utility",
                Action = (a) =>
                {
                    var SteamGame = PlayniteApi.Database.Games.Where(x => x.IsInstalled && Steam.IsGameSteamGame(x));

                    IEnumerable<string> appids = SteamGame.Select(x => x.GameId).ToList();
                    string pluginPath = GetPluginUserDataPath();
                    string pluginGreenLumaPath = Path.Combine(pluginPath, "GreenLuma");

                    string regexPattern = string.Join("|", AchievementRegex, GreenLumaDLL86Regex, GreenLumaDLL64Regex, InjectorRegex, X86launcherRegex, FamilyRegex, DeleteSteamAppCacheRegex, StealthRegex);
                    IEnumerable<FileInfo> greenlumaFiles = FileSystem.GetFiles(pluginGreenLumaPath,
                                                                               regexPattern,
                                                                               RegexOptions.IgnoreCase);
                    GreenLumaTasks.StartGreenLumaJob(PlayniteApi, appids, greenlumaFiles);
                }
            };
            yield return new MainMenuItem
            {
                Icon = "SEU_Ticket",
                Description = ResourceProvider.GetString("LOCSEU_LoadTickets"),
                MenuSection = "@Steam Emu Utility",
                Action = (a) =>
                {
                    GreenLumaTasks.LoadTicket(PlayniteApi);
                }
            };
            yield return new MainMenuItem
            {
                Icon = "SEU_Gear",
                Description = ResourceProvider.GetString("LOCSEU_OpenAcfGenerator"),
                MenuSection = "@Steam Emu Utility",
                Action = (a) =>
                {
                    ShowAcfGenerator();
                }
            };
        }
        public override IEnumerable<GameMenuItem> GetGameMenuItems(GetGameMenuItemsArgs args)
        {
            var steamGame = args.Games
                .Where(x => x.IsInstalled && Steam.IsGameSteamGame(x))
                .ToList();
            int steamGameCount = steamGame.Count();

            var otherSteamLinkedGame = args.Games
                .Where(x => x.IsInstalled && !Steam.IsGameSteamGame(x) && Steam.IsGameSteamLinked(x))
                .ToList();
            int otherSteamLinkedGameCount = otherSteamLinkedGame.Count();

            // Doesn't allow mixing genuine + other steam games
            if (otherSteamLinkedGameCount >= 1 && steamGameCount >= 1) yield break;

            if (otherSteamLinkedGameCount >= 1)
            {
                yield return new GameMenuItem
                {
                    Icon = "SEU_CheckIco",
                    Description = ResourceProvider.GetString("LOCSEU_EnableGoldberg"),
                    MenuSection = "Goldberg",
                    Action = (a) =>
                    {
                        int count = Goldberg.AddGoldbergFeature(otherSteamLinkedGame, PlayniteApi);
                        PlayniteApi.Dialogs.ShowMessage(string.Format(ResourceProvider.GetString("LOCSEU_AddGoldberg"), count), "Steam Emu Utility");
                    }
                };
                yield return new GameMenuItem
                {
                    Icon = "SEU_DisallowIco",
                    Description = ResourceProvider.GetString("LOCSEU_DisableGoldberg"),
                    MenuSection = "Goldberg",
                    Action = (a) =>
                    {
                        SetAlwaysGbe(otherSteamLinkedGame, false);
                        int count = Goldberg.RemoveGoldbergFeature(otherSteamLinkedGame, PlayniteApi);
                        PlayniteApi.Dialogs.ShowMessage(string.Format(ResourceProvider.GetString("LOCSEU_RemoveGoldbergFeature"), count), "Steam Emu Utility");
                    }
                };
                yield return GetAlwaysGbeMenuItem(otherSteamLinkedGame);
                yield return new GameMenuItem
                {
                    Icon = "SEU_DeleteIco",
                    Description = string.Format(ResourceProvider.GetString("LOCSEU_ResetAchievement"), otherSteamLinkedGameCount),
                    MenuSection = "Goldberg",
                    Action = (a) =>
                    {
                        GoldbergTasks.ResetAchievementFile(otherSteamLinkedGame, PlayniteApi);
                    }
                };
                yield return new GameMenuItem
                {
                    Icon = "SEU_SettingIco",
                    Description = string.Format(ResourceProvider.GetString("LOCSEU_OpenGoldbergGenerator"), otherSteamLinkedGameCount),
                    MenuSection = "Goldberg",
                    Action = (a) =>
                    {
                        if (otherSteamLinkedGameCount == 0)
                        {
                            PlayniteApi.Dialogs.ShowErrorMessage(ResourceProvider.GetString("LOCSEU_Error0SteamGame"));
                            return;
                        }
                        ShowGoldbergConfig(otherSteamLinkedGame);
                    }
                };
                if (otherSteamLinkedGameCount == 1)
                {
                    yield return new GameMenuItem
                    {
                        Icon = "SEU_ModIcon",
                        Description = ResourceProvider.GetString("LOCSEU_GBOpenModManager"),
                        MenuSection = "Goldberg",
                        Action = (a) =>
                        {
                            ShowGoldbergModManager(otherSteamLinkedGame.FirstOrDefault());
                        }
                    };
                }
            }

            if (steamGameCount == 1)
            {
                yield return new GameMenuItem
                {
                    Icon = "SEU_SteamIco",
                    Description = ResourceProvider.GetString("LOCSEU_ManageDLC"),
                    Action = (a) =>
                    {
                        ShowDlcOption(steamGame.FirstOrDefault());
                    }
                };
            }
            if (steamGameCount >= 1)
            {
                yield return new GameMenuItem
                {
                    Icon = "SEU_CheckIco",
                    Description = ResourceProvider.GetString("LOCSEU_EnableGoldberg"),
                    MenuSection = "Goldberg",
                    Action = (a) =>
                    {
                        int count = Goldberg.AddGoldbergFeature(steamGame, PlayniteApi);
                        PlayniteApi.Dialogs.ShowMessage(string.Format(ResourceProvider.GetString("LOCSEU_AddGoldberg"), count), "Steam Emu Utility");
                    }
                };
                yield return new GameMenuItem
                {
                    Icon = "SEU_DisallowIco",
                    Description = ResourceProvider.GetString("LOCSEU_DisableGoldberg"),
                    MenuSection = "Goldberg",
                    Action = (a) =>
                    {
                        SetAlwaysGbe(steamGame, false);
                        int count = Goldberg.RemoveGoldbergFeature(steamGame, PlayniteApi);
                        PlayniteApi.Dialogs.ShowMessage(string.Format(ResourceProvider.GetString("LOCSEU_RemoveGoldbergFeature"), count), "Steam Emu Utility");
                    }
                };
                yield return GetAlwaysGbeMenuItem(steamGame);
                yield return new GameMenuItem
                {
                    Icon = "SEU_DeleteIco",
                    Description = string.Format(ResourceProvider.GetString("LOCSEU_ResetAchievement"), steamGameCount),
                    MenuSection = "Goldberg",
                    Action = (a) =>
                    {
                        GoldbergTasks.ResetAchievementFile(steamGame, PlayniteApi);
                    }
                };
                yield return new GameMenuItem
                {
                    Icon = "SEU_SettingIco",
                    Description = string.Format(ResourceProvider.GetString("LOCSEU_OpenGoldbergGenerator"), steamGameCount),
                    MenuSection = "Goldberg",
                    Action = (a) =>
                    {
                        if (steamGameCount == 0)
                        {
                            PlayniteApi.Dialogs.ShowErrorMessage(ResourceProvider.GetString("LOCSEU_Error0SteamGame"));
                            return;
                        }
                        ShowGoldbergConfig(steamGame);
                    }
                };
                if (steamGameCount == 1)
                {
                    yield return new GameMenuItem
                    {
                        Icon = "SEU_ModIcon",
                        Description = ResourceProvider.GetString("LOCSEU_GBOpenModManager"),
                        MenuSection = "Goldberg",
                        Action = (a) =>
                        {
                            ShowGoldbergModManager(steamGame.FirstOrDefault());
                        }
                    };
                }
                yield return new GameMenuItem
                {
                    Icon = "SEU_CheckIco",
                    Description = ResourceProvider.GetString("LOCSEU_GameOnly"),
                    MenuSection = $"GreenLuma|[{ResourceProvider.GetString("LOCSEU_NormalMode")}]",
                    Action = (a) =>
                    {
                        int count = GreenLuma.AddNormalGameOnlyFeature(steamGame, PlayniteApi);
                        PlayniteApi.Dialogs.ShowMessage(string.Format(ResourceProvider.GetString("LOCSEU_AddGreenLumaNormal"), count), "Steam Emu Utility");
                    }
                };
                yield return new GameMenuItem
                {
                    Icon = "SEU_CheckIco",
                    Description = ResourceProvider.GetString("LOCSEU_DLCOnly"),
                    MenuSection = $"GreenLuma|[{ResourceProvider.GetString("LOCSEU_NormalMode")}]",
                    Action = (a) =>
                    {
                        int count = GreenLuma.AddNormalDLCOnlyFeature(steamGame, PlayniteApi);
                        PlayniteApi.Dialogs.ShowMessage(string.Format(ResourceProvider.GetString("LOCSEU_AddGreenLumaNormal"), count), "Steam Emu Utility");
                    }
                };
                yield return new GameMenuItem
                {
                    Icon = "SEU_CheckIco",
                    Description = ResourceProvider.GetString("LOCSEU_GameAndDLC"),
                    MenuSection = $"GreenLuma|[{ResourceProvider.GetString("LOCSEU_NormalMode")}]",
                    Action = (a) =>
                    {
                        int count = GreenLuma.AddNormalGameAndDLCFeature(steamGame, PlayniteApi);
                        PlayniteApi.Dialogs.ShowMessage(string.Format(ResourceProvider.GetString("LOCSEU_AddGreenLumaNormal"), count), "Steam Emu Utility");
                    }
                };
                yield return new GameMenuItem
                {
                    Icon = "SEU_CheckIco",
                    Description = ResourceProvider.GetString("LOCSEU_GameOnly"),
                    MenuSection = $"GreenLuma|[{ResourceProvider.GetString("LOCSEU_StealthMode")}]",
                    Action = (a) =>
                    {
                        int count = GreenLuma.AddStealthGameOnlyFeature(steamGame, PlayniteApi);
                        PlayniteApi.Dialogs.ShowMessage(string.Format(ResourceProvider.GetString("LOCSEU_AddGreenLumaStealth"), count), "Steam Emu Utility");
                    }
                };
                yield return new GameMenuItem
                {
                    Icon = "SEU_CheckIco",
                    Description = ResourceProvider.GetString("LOCSEU_DLCOnly"),
                    MenuSection = $"GreenLuma|[{ResourceProvider.GetString("LOCSEU_StealthMode")}]",
                    Action = (a) =>
                    {
                        int count = GreenLuma.AddStealthDLCOnlyFeature(steamGame, PlayniteApi);
                        PlayniteApi.Dialogs.ShowMessage(string.Format(ResourceProvider.GetString("LOCSEU_AddGreenLumaStealth"), count), "Steam Emu Utility");
                    }
                };
                yield return new GameMenuItem
                {
                    Icon = "SEU_CheckIco",
                    Description = ResourceProvider.GetString("LOCSEU_GameAndDLC"),
                    MenuSection = $"GreenLuma|[{ResourceProvider.GetString("LOCSEU_StealthMode")}]",
                    Action = (a) =>
                    {
                        int count = GreenLuma.AddStealthGameAndDLCFeature(steamGame, PlayniteApi);
                        PlayniteApi.Dialogs.ShowMessage(string.Format(ResourceProvider.GetString("LOCSEU_AddGreenLumaStealth"), count), "Steam Emu Utility");
                    }
                };
                yield return new GameMenuItem
                {
                    Icon = "SEU_CheckIco",
                    Description = ResourceProvider.GetString("LOCSEU_GameOnly"),
                    MenuSection = "GreenLuma|[Family Beta]",
                    Action = (a) =>
                    {
                        int count = GreenLuma.AddFamilyGameOnlyFeature(steamGame, PlayniteApi);
                        PlayniteApi.Dialogs.ShowMessage(string.Format(ResourceProvider.GetString("LOCSEU_AddGreenLumaFamilySharing"), count), "Steam Emu Utility");
                    }
                };
                yield return new GameMenuItem
                {
                    Icon = "SEU_CheckIco",
                    Description = ResourceProvider.GetString("LOCSEU_DLCOnly"),
                    MenuSection = "GreenLuma|[Family Beta]",
                    Action = (a) =>
                    {
                        int count = GreenLuma.AddFamilyDLCOnlyFeature(steamGame, PlayniteApi);
                        PlayniteApi.Dialogs.ShowMessage(string.Format(ResourceProvider.GetString("LOCSEU_AddGreenLumaFamilySharing"), count), "Steam Emu Utility");
                    }
                };
                yield return new GameMenuItem
                {
                    Icon = "SEU_CheckIco",
                    Description = ResourceProvider.GetString("LOCSEU_GameAndDLC"),
                    MenuSection = "GreenLuma|[Family Beta]",
                    Action = (a) =>
                    {
                        int count = GreenLuma.AddFamilyGameAndDLCFeature(steamGame, PlayniteApi);
                        PlayniteApi.Dialogs.ShowMessage(string.Format(ResourceProvider.GetString("LOCSEU_AddGreenLumaFamilySharing"), count), "Steam Emu Utility");
                    }
                };
                yield return new GameMenuItem
                {
                    Icon = "SEU_DisallowIco",
                    Description = ResourceProvider.GetString("LOCSEU_DisableGreenLuma"),
                    MenuSection = "GreenLuma",
                    Action = (a) =>
                    {
                        int count = GreenLuma.DisableGreenLuma(steamGame, PlayniteApi);
                        PlayniteApi.Dialogs.ShowMessage(string.Format(ResourceProvider.GetString("LOCSEU_RemoveGreenlumaFeature"), count), "Steam Emu Utility");
                    }
                };
            }
        }
        void ShowDlcOption(Game game)
        {
            var window = PlayniteApi.Dialogs.CreateWindow(new WindowCreationOptions
            {
                ShowMinimizeButton = false
            });

            var viewModel = new DlcManagerViewModels(PlayniteApi, game, settings.Settings.SteamWebApi, GetPluginUserDataPath());

            window.Height = 500;
            window.Width = 1080;
            window.Title = ResourceProvider.GetString("LOCSEU_DlcManagerWindow");
            window.Content = new ManageDlcView();
            window.DataContext = viewModel;
            window.Owner = PlayniteApi.Dialogs.GetCurrentAppWindow();
            window.WindowStartupLocation = WindowStartupLocation.CenterScreen;

            window.Closed += (sender, e) => viewModel.Dispose();

            window.ShowDialog();
        }
        void ShowGoldbergConfig(IEnumerable<Game> games)
        {
            var window = PlayniteApi.Dialogs.CreateWindow(new WindowCreationOptions
            {
                ShowMinimizeButton = false
            });

            var viewModel = new GoldbergConfigViewModel(this, settings.Settings, games);

            window.Height = 440;
            window.Width = 780;
            window.Title = ResourceProvider.GetString("LOCSEU_GoldbergConfigGenerator");
            window.Content = new GoldbergConfigView();
            window.DataContext = viewModel;
            window.Owner = PlayniteApi.Dialogs.GetCurrentAppWindow();
            window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            window.Closed += (sender, e) => viewModel.Dispose();

            if (viewModel.GamesCount >= 2)
            {
                window.Width = 1100;
            }

            window.ShowDialog();
        }
        void ShowGoldbergModManager(Game game)
        {
            var window = PlayniteApi.Dialogs.CreateWindow(new WindowCreationOptions
            {
                ShowMinimizeButton = false
            });

            var viewModel = new GoldbergModManagerViewModels(this, game)
            {
                RequestClose = () => window.Close()
            };
            window.Height = 440;
            window.Width = 750;
            window.Title = ResourceProvider.GetString("LOCSEU_GBModManager");
            window.Content = new GoldbergModManagerView();
            window.DataContext = viewModel;
            window.Owner = PlayniteApi.Dialogs.GetCurrentAppWindow();
            window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            window.ShowDialog();
        }
        void ShowAcfGenerator()
        {
            var window = PlayniteApi.Dialogs.CreateWindow(new WindowCreationOptions
            {
                ShowMinimizeButton = false
            });
            var viewModel = new AcfGeneratorViewModels(PlayniteApi);

            window.Height = 440;
            window.Width = 1000;
            window.Title = ResourceProvider.GetString("LOCSEU_ACFGenerator");
            window.Content = new AcfGeneratorView();
            window.DataContext = viewModel;
            window.Owner = PlayniteApi.Dialogs.GetCurrentAppWindow();
            window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            window.Closed += (sender, e) => viewModel.Dispose();

            window.ShowDialog();
        }
        public override void OnGameStarting(OnGameStartingEventArgs args)
        {
            Game game = args.Game;

            bool isSteamGameOrHasGoldberg = Steam.IsGameSteamGameOrHasGoldbergFeature(game);

            // Goldberg feature can apply to non-steam games, so we need to check if it has goldberg
            if (!isSteamGameOrHasGoldberg)
            {
                return;
            }

            bool goldberg = PlayniteUtilities.HasFeature(game, Goldberg.GoldbergFeature);
            bool greenLumaStealth = PlayniteUtilities.HasFeature(game, StealthModeFeature);
            bool greenLumaFamily = PlayniteUtilities.HasFeature(game, FamilySharingModeFeatuere);
            bool greenLumaNormal = PlayniteUtilities.HasFeature(game, NormalModeFeature);
            bool hasGreenLumaFeature = greenLumaNormal || greenLumaStealth || greenLumaFamily;

            int glFeature = (greenLumaNormal ? 1 : 0) + (greenLumaStealth ? 1 : 0) + (greenLumaFamily ? 1 : 0);
            bool glFeatureInvalid = glFeature >= 2;

            if (goldberg)
            {
                // dont execute the next code if the game have any gl feature mode
                if (hasGreenLumaFeature)
                {
                    PlayniteApi.Dialogs.ShowErrorMessage(ResourceProvider.GetString("LOCSEU_GreenLumaErrorFeatureGoldberg"));
                    args.CancelStartup = true;
                    return;
                }
                return;
            }
            // dont execute the next code if the game doesnt have any gl feature
            else if (!hasGreenLumaFeature)
            {
                return;
            }
            // return a dialog error if gl feature is invalid
            else if (glFeatureInvalid)
            {
                PlayniteApi.Dialogs.ShowErrorMessage(ResourceProvider.GetString("LOCSEU_GreenLumaErrorFeature"));
                args.CancelStartup = true;
                return;
            }

            PlayniteApi.Dialogs.ActivateGlobalProgress(progress => InjectGreenLuma(progress, args), new GlobalProgressOptions("Steam Emu Utility", true));
        }
        public override void OnGameStarted(OnGameStartedEventArgs args)
        {
            Game game = args.Game;

            bool isSteamGame = Steam.IsGameSteamGame(game);

            if (!isSteamGame)
            {
                return;
            }

            bool injected = PlayniteUtilities.HasFeature(game, FamilySharingModeFeatuere) || PlayniteUtilities.HasFeature(game, StealthModeFeature);
            if (!settings.Settings.StealthFamilyAnyFolder && injected)
            {
                string steamDir = Steam.GetSteamDirectory();
                for (int i = 0; i < 3; i++)
                {
                    try
                    {
                        FileSystem.DeleteDirectory(Path.Combine(steamDir, "applist"));
                        FileSystem.DeleteFile(Path.Combine(steamDir, "User32.dll"));
                        foreach (var file in FileSystem.GetFiles(steamDir, StealthRegex, RegexOptions.IgnoreCase, SearchOption.TopDirectoryOnly))
                        {
                            file.Delete();
                        }
                        break;
                    }
                    catch
                    {
                        Thread.Sleep(TimeSpan.FromSeconds(2));
                    }
                }
            }
        }
        private void InjectGreenLuma(GlobalProgressActionArgs globalProgressActionArgs, OnGameStartingEventArgs onGameStartingEventArgs)
        {
            Game game = onGameStartingEventArgs.Game;

            bool greenLumaStealth = PlayniteUtilities.HasFeature(game, StealthModeFeature);
            bool greenLumaFamily = PlayniteUtilities.HasFeature(game, FamilySharingModeFeatuere);
            bool greenLumaNormal = PlayniteUtilities.HasFeature(game, NormalModeFeature);
            bool greenLumaGameUnlocking = PlayniteUtilities.HasFeature(game, GameUnlockingFeature);
            bool greenLumaDLCUnlocking = PlayniteUtilities.HasFeature(game, DLCUnlockingFeature);

            string pluginPath = GetPluginUserDataPath();
            string pluginGreenLumaPath = Path.Combine(pluginPath, "GreenLuma");

            string regexPattern = string.Join("|", AchievementRegex, GreenLumaDLL86Regex, GreenLumaDLL64Regex, InjectorRegex, X86launcherRegex, FamilyRegex, DeleteSteamAppCacheRegex, StealthRegex);
            string regexPatternNormal = string.Join("|", AchievementRegex, GreenLumaDLL86Regex, GreenLumaDLL64Regex, InjectorRegex, X86launcherRegex);
            IEnumerable<FileInfo> greenlumaFiles = FileSystem.GetFiles(pluginGreenLumaPath,
                                                                       regexPattern,
                                                                       RegexOptions.IgnoreCase);

            globalProgressActionArgs.Text = string.Format(ResourceProvider.GetString("LOCSEU_Processing"), game.Name);

            // if greenluma files doesnt exists in plugin userdata path then return.
            if (greenLumaNormal)
            {
                if (!GreenLumaFilesExists(greenlumaFiles, GreenLumaMode.Normal))
                {
                    PlayniteApi.Dialogs.ShowErrorMessage(ResourceProvider.GetString("LOCSEU_GreenLumaErrorFileMissing"));
                    onGameStartingEventArgs.CancelStartup = true;
                    return;
                }
            }
            else if (greenLumaStealth)
            {
                if (!GreenLumaFilesExists(greenlumaFiles, GreenLumaMode.Stealth))
                {
                    PlayniteApi.Dialogs.ShowErrorMessage(ResourceProvider.GetString("LOCSEU_GreenLumaErrorFileMissing"));
                    onGameStartingEventArgs.CancelStartup = true;
                    return;
                }
            }
            else if (greenLumaFamily)
            {
                if (!GreenLumaFilesExists(greenlumaFiles, GreenLumaMode.Family))
                {
                    PlayniteApi.Dialogs.ShowErrorMessage(ResourceProvider.GetString("LOCSEU_GreenLumaErrorFileMissing"));
                    onGameStartingEventArgs.CancelStartup = true;
                    return;
                }
            }

            string appid = game.GameId;
            var appids = new List<string>();

            if (greenLumaGameUnlocking)
            {
                appids.Add(appid);
            }
            if (greenLumaDLCUnlocking)
            {
                if (!DlcManager.HasGameInfo(pluginPath, appid))
                {
                    using (var steam = new SteamService())
                    {
                        PlayniteApi.Dialogs.ActivateGlobalProgress((progress) =>
                        {
                            progress.Text = ResourceProvider.GetString("LOCSEU_GettingDlcInfo");

                            Action<string> progressUpdateHandler = (a) => progress.Text = a;

                            steam.Callbacks.OnProgressUpdate += progressUpdateHandler;
                            progress.CancelToken.Register(() =>
                            {
                                steam.Callbacks.OnProgressUpdate -= progressUpdateHandler;
                                steam.Dispose();
                                return;
                            });
                            GreenLumaGenerator.GenerateDLC(game, steam, progress, settings.Settings.SteamWebApi, pluginPath);
                        }, new GlobalProgressOptions("Steam Emu Utility", true));
                    }
                }
                if (DlcManager.HasDLC(pluginPath, appid))
                {
                    var appidsDLC = DlcManager.GetDLCAppid(pluginPath, appid);
                    if (!appidsDLC.Any())
                    {
                        if (PlayniteApi.Dialogs.ShowMessage(ResourceProvider.GetString("LOCSEU_NoDLCEnabled"),
                            ResourceProvider.GetString("LOCSEU_DLCUnlocker"), MessageBoxButton.YesNo, MessageBoxImage.Exclamation) == MessageBoxResult.No)
                        {
                            onGameStartingEventArgs.CancelStartup = true;
                            return;
                        }
                    }
                    else
                    {
                        appids.AddRange(DlcManager.GetDLCAppid(pluginPath, appid));
                    }
                }
            }

            // abort if appids 0, since its useless to use greenluma with 0 appids
            if (appids.Count == 0)
            {
                return;
            }

            if (greenLumaNormal)
            {
                greenlumaFiles = FileSystem.GetFiles(pluginGreenLumaPath, regexPatternNormal, RegexOptions.IgnoreCase);
                GreenLumaTasks.StartGreenLumaJob(onGameStartingEventArgs, PlayniteApi, this, settings.Settings, appids, GreenLumaMode.Normal, greenlumaFiles);
            }
            else if (greenLumaStealth)
            {
                GreenLumaTasks.StartGreenLumaJob(onGameStartingEventArgs, PlayniteApi, this, settings.Settings, appids, GreenLumaMode.Stealth, greenlumaFiles);
            }
            else if (greenLumaFamily)
            {
                GreenLumaTasks.StartGreenLumaJob(onGameStartingEventArgs, PlayniteApi, this, settings.Settings, appids, GreenLumaMode.Family, greenlumaFiles);
            }
            if (globalProgressActionArgs.CancelToken.IsCancellationRequested)
            {
                Steam.ShutdownSteam();
                CommonGameShutdownLogic(game);
                onGameStartingEventArgs.CancelStartup = true;
            }
        }
        public override void OnGameStartupCancelled(OnGameStartupCancelledEventArgs args)
        {
            if (!Steam.IsGameSteamGameOrHasGoldbergFeature(args.Game))
            {
                return;
            }
            CommonGameShutdownLogic(args.Game);
        }
        public override void OnGameStopped(OnGameStoppedEventArgs args)
        {
            if (!Steam.IsGameSteamGameOrHasGoldbergFeature(args.Game))
            {
                return;
            }
            CommonGameShutdownLogic(args.Game);
        }
        public override void OnApplicationStarted(OnApplicationStartedEventArgs args)
        {

            if (settings.Settings.CheckGoldbergUpdate)
            {
                Task.Run(() =>
                {
                    if (InternetCommon.Internet.IsInternetAvailable())
                    {
                        if (settings.Settings.CheckGoldbergUpdate)
                        {
                            GoldbergTasks.CheckForUpdate(PlayniteApi, settings, this);
                        }
                    }

                });
            }
            if (settings.Settings.CleanGreenLumaStartup)
            {
                string steamDir = Steam.GetSteamDirectory();

                if (!FileSystem.DirectoryExists(steamDir))
                {
                    return;
                }

                string notificationIdSteamRunning = Id.ToString() + "Clean GreenLuma Startup";

                if (Steam.IsSteamRunning())
                {
                    PlayniteApi.Notifications.Add(new NotificationMessage(notificationIdSteamRunning, ResourceProvider.GetString("LOCSEU_SteamIsRunningNotification"),
                    NotificationType.Info));
                    cleanGLTask = CleanGLAfterSteamExitTask();
                }
                else
                {
                    cleanGLTask = CleanGLAfterSteamExitTask();
                }
                cleanGLTask.ContinueWith(t => { PlayniteApi.Notifications.Remove(notificationIdSteamRunning); });
            }
        }
        public override ISettings GetSettings(bool firstRunSettings)
        {
            return settings;
        }
        public override UserControl GetSettingsView(bool firstRunSettings)
        {
            return new SteamEmuUtilitySettingsView();
        }
        private async void CommonGameShutdownLogic(Game game)
        {
            if (game.Features != null)
            {
                bool goldberg = PlayniteUtilities.HasFeature(game, Goldberg.GoldbergFeature);
                bool greenLumaStealth = PlayniteUtilities.HasFeature(game, StealthModeFeature);
                bool greenLumaFamily = PlayniteUtilities.HasFeature(game, FamilySharingModeFeatuere);
                bool greenLumaNormal = PlayniteUtilities.HasFeature(game, NormalModeFeature);
                bool hasGreenLumaFeature = greenLumaNormal || greenLumaStealth || greenLumaFamily;

                string pluginPath = GetPluginUserDataPath();

                if (goldberg)
                {
                    if (hasGreenLumaFeature)
                    {
                        return;
                    }
                    string pluginGoldbergPath = Path.Combine(pluginPath, "Goldberg");
                    string steamSettingsPath = Path.Combine(pluginGoldbergPath, "steam_settings");
                    string coldClientLoaderiniPath = Path.Combine(pluginGoldbergPath, "ColdClientLoader.ini");

                    FileSystem.DeleteDirectory(steamSettingsPath);
                    FileSystem.DeleteFile(coldClientLoaderiniPath);

                    if (settings.Settings.OpenSteamAfterExit)
                    {
                        if (!Goldberg.ColdClientExists(pluginGoldbergPath, out List<string> _))
                        {
                            return;
                        }

                        string pluginGreenLumaPath = Path.Combine(pluginPath, "GreenLuma");

                        string regexPattern = string.Join("|", AchievementRegex, GreenLumaDLL86Regex, GreenLumaDLL64Regex, InjectorRegex, X86launcherRegex, FamilyRegex, DeleteSteamAppCacheRegex);
                        IEnumerable<FileInfo> greenlumaFiles = FileSystem.GetFiles(pluginGreenLumaPath,
                                                                                   regexPattern,
                                                                                   RegexOptions.IgnoreCase);

                        string appid = Steam.GetEmuAppId(game);
                        GreenLumaTasks.StartGreenLumaJob(PlayniteApi, new List<string> { appid }, greenlumaFiles);
                        return;
                    }

                    return;
                }
                else if (hasGreenLumaFeature)
                {
                    if (!settings.Settings.CleanGreenLuma)
                    {
                        return;
                    }
                    // if using any folder method for stealth/family mode, it doesnt leave any greenlumafiles in steam folder so we dont have to clean any greenlumafiles.
                    if (settings.Settings.StealthFamilyAnyFolder && greenLumaStealth || greenLumaFamily)
                    {
                        return;
                    }

                    if (cleanGLTask != null)
                    {
                        return;
                    }

                    string notificationIdSteamRunning = Id.ToString() + "Clean GreenLuma with Steam running";
                    string notificationIdClean = Id.ToString() + "Clean GreenLuma";
                    NotificationMessage notificationMessageFinish = new NotificationMessage(notificationIdClean,
                                ResourceProvider.GetString("LOCSEU_GreenLumaCleanTaskFinish"), NotificationType.Info);

                    if (Steam.IsSteamRunning())
                    {
                        PlayniteApi.Notifications.Add(new NotificationMessage(notificationIdSteamRunning, ResourceProvider.GetString("LOCSEU_SteamIsRunningNotification"),
                            NotificationType.Info));
                        PlayniteApi.Notifications.Remove(notificationIdClean);
                    }

                    string steamDir = Steam.GetSteamDirectory();

                    var dirGreenLumaOnSteam = FileSystem.GetDirectories(steamDir, GreenLumaDirectoriesRegex, RegexOptions.IgnoreCase);

                    var fileGreenLumaOnSteam = FileSystem.GetFiles(steamDir, GreenLumaFilesRegex, RegexOptions.IgnoreCase);

                    var fileGreenLumaOnSteamBin = FileSystem.GetFiles(Path.Combine(steamDir, "bin"), X86launcherRegex, RegexOptions.IgnoreCase);

                    fileGreenLumaOnSteam = fileGreenLumaOnSteam.Union(fileGreenLumaOnSteamBin);

                    if (settings.Settings.CleanMode == 0)
                    {
                        CloseSteam();
                    }

                    cleanGLTask = CleanGLAfterSteamExitTask();

                    await cleanGLTask;
                    PlayniteApi.Notifications.Add(notificationMessageFinish);
                    PlayniteApi.Notifications.Remove(notificationIdSteamRunning);
                }

            }
        }
        async Task CleanGLAfterSteamExitTask()
        {
            while (Steam.IsSteamRunning())
            {
                await Task.Delay(TimeSpan.FromSeconds(1));
            }
            try
            {
                GreenLumaTasks.CleanGreenLuma(Steam.GetSteamDirectory(), Path.Combine(GetPluginUserDataPath(), "Backup"));
            }
            catch (Exception ex)
            {
                logger.Error(ex.Message);
            }
            finally
            {
                cleanGLTask = null;
            }
        }
        void CloseSteam()
        {
            var steamProcesses = ProcessUtilities.GetProcesses("steam");

            foreach (var steamProcess in steamProcesses)
            {
                try
                {
                    ProcessUtilities.StartProcessHidden("cmd.exe", $"/c taskkill /PID {steamProcess.Id} /F");
                }
                catch (Exception ex)
                {
                    PlayniteApi.Dialogs.ShowErrorMessage(ex.Message);
                }
            }
        }
    }
}
