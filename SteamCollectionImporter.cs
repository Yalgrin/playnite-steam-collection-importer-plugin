using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using Playnite.SDK;
using Playnite.SDK.Events;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;
using SteamCollectionImporter.Exceptions;
using SteamCollectionImporter.Settings;

namespace SteamCollectionImporter
{
    // ReSharper disable once ClassNeverInstantiated.Global
    public class SteamCollectionImporter : GenericPlugin
    {
        private static readonly Guid SteamPluginId = Guid.Parse("cb91dfc9-b977-43bf-8e70-55f46e410fab");
        private static readonly Guid SteamFamilyGroupPluginId = Guid.Parse("961a2c92-6384-4d00-b5e7-66f4b70ac37c");

        private const string SteamFamilyGroupCategory = "Steam Family";

        private const string NotificationId = "Yalgrin-SteamCollectionImporter-Notification";

        private static readonly ILogger Logger = LogManager.GetLogger();

        public override Guid Id { get; } = Guid.Parse("1e6cc38b-3610-4f52-9630-c7950f3424f3");

        private IPlayniteAPI Api { get; }

        private SteamCollectionImporterViewModel Settings { get; }

        public SteamCollectionImporter(IPlayniteAPI api) : base(api)
        {
            Api = api;
            Settings = new SteamCollectionImporterViewModel(this);
            Properties = new GenericPluginProperties
            {
                HasSettings = true
            };
        }

        public override ISettings GetSettings(bool firstRunSettings)
        {
            return Settings;
        }

        public override UserControl GetSettingsView(bool firstRunSettings)
        {
            return new SimpleSyncPluginSettingsView();
        }

        public override IEnumerable<MainMenuItem> GetMainMenuItems(GetMainMenuItemsArgs args)
        {
            var sectionName = ResourceProvider.GetString("LOC_Yalgrin_SteamCollectionImporter_Menu_SectionName");
            yield return new MainMenuItem
            {
                MenuSection = $"@{sectionName}",
                Description =
                    ResourceProvider.GetString("LOC_Yalgrin_SteamCollectionImporter_Menu_ImportCollectionsForAllGames"),
                Action = a => ImportSteamCategories()
            };
            yield return new MainMenuItem
            {
                MenuSection = $"@{sectionName}",
                Description =
                    ResourceProvider.GetString(
                        "LOC_Yalgrin_SteamCollectionImporter_Menu_ImportCollectionsForFilteredGames"),
                Action = a => ImportSteamCategories(GetFilteredGameIds())
            };
            yield return new MainMenuItem
            {
                MenuSection = $"@{sectionName}",
                Description =
                    ResourceProvider.GetString(
                        "LOC_Yalgrin_SteamCollectionImporter_Menu_ImportCollectionsForSelectedGames"),
                Action = a => ImportSteamCategories(GetSelectedGameIds())
            };
        }

        public override IEnumerable<GameMenuItem> GetGameMenuItems(GetGameMenuItemsArgs args)
        {
            if (args.Games.All(g => !IsSupported(g)))
            {
                yield break;
            }

            yield return new GameMenuItem
            {
                MenuSection = ResourceProvider.GetString("LOC_Yalgrin_SteamCollectionImporter_Menu_SectionName"),
                Description = ResourceProvider.GetString("LOC_Yalgrin_SteamCollectionImporter_Menu_ImportCollections"),
                Action = a => ImportSteamCategories(args.Games.Select(g => g.Id).ToList())
            };
        }

        private List<Guid> GetFilteredGameIds()
        {
            return PlayniteApi.MainView.UIDispatcher.Invoke(() =>
            {
                return PlayniteApi.MainView.FilteredGames.ConvertAll(g => g.Id);
            });
        }

        private List<Guid> GetSelectedGameIds()
        {
            return PlayniteApi.MainView.UIDispatcher.Invoke(() =>
            {
                return PlayniteApi.MainView.SelectedGames.ToList().ConvertAll(g => g.Id);
            });
        }

        private void ImportSteamCategories(List<Guid> gameIds = null)
        {
            var caption = ResourceProvider.GetString("LOC_Yalgrin_SteamCollectionImporter_Menu_SectionName");
            try
            {
                var messageBoxResult = Api.Dialogs.ShowMessage(
                    ResourceProvider.GetString("LOC_Yalgrin_SteamCollectionImporter_Confirmation"),
                    caption,
                    MessageBoxButton.OKCancel,
                    MessageBoxImage.Warning);
                if (messageBoxResult != MessageBoxResult.OK)
                {
                    return;
                }

                var addedCategories = 0;
                var changedGames = 0;

                DoActualImport(gameIds, ref addedCategories, ref changedGames);

                Api.Dialogs.ShowMessage(
                    FormatSuccessMessage(addedCategories, changedGames, "LOC_Yalgrin_SteamCollectionImporter_Done"),
                    caption,
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (SteamLibraryNotFoundException e)
            {
                Logger.Error(e, "Failed to import collections");
                Api.Dialogs.ShowErrorMessage(
                    ResourceProvider.GetString("LOC_Yalgrin_SteamCollectionImporter_NoSteamLibrary"), caption);
            }
            catch (Exception e)
            {
                Logger.Error(e, "Failed to import collections");
                Api.Dialogs.ShowErrorMessage(ResourceProvider.GetString("LOC_Yalgrin_SteamCollectionImporter_Error"),
                    caption);
            }
        }

        public override void OnLibraryUpdated(OnLibraryUpdatedEventArgs args)
        {
            if (!Settings.Settings.ImportOnLibraryUpdate)
            {
                return;
            }

            try
            {
                var addedCategories = 0;
                var changedGames = 0;

                DoActualImport(null, ref addedCategories, ref changedGames);

                Api.Notifications.Remove(NotificationId);
                Api.Notifications.Add(new NotificationMessage(NotificationId,
                    FormatSuccessMessage(addedCategories, changedGames,
                        "LOC_Yalgrin_SteamCollectionImporter_Notification_ImportSuccessful"),
                    NotificationType.Info));
            }
            catch (SteamLibraryNotFoundException e)
            {
                Logger.Error(e, "Failed to import collections");
                Api.Notifications.Remove(NotificationId);
                Api.Notifications.Add(new NotificationMessage(NotificationId,
                    GetLocalizedString("LOC_Yalgrin_SteamCollectionImporter_Notification_NoSteamLibrary"),
                    NotificationType.Error));
            }
            catch (Exception e)
            {
                Logger.Error(e, "Failed to import collections");
                Api.Notifications.Remove(NotificationId);
                Api.Notifications.Add(new NotificationMessage(NotificationId,
                    GetLocalizedString("LOC_Yalgrin_SteamCollectionImporter_Notification_Error"),
                    NotificationType.Error));
            }
        }

        private void DoActualImport(List<Guid> gameIds, ref int addedCategories, ref int changedGames)
        {
            var importedCategories = ImportCategories();

            var db = Api.Database;
            using (db.BufferedUpdate())
            {
                var categoryNameToId = PrepareCategories(importedCategories, ref addedCategories);
                ModifyGames(gameIds, importedCategories, categoryNameToId, ref changedGames);
            }
        }

        private static ImportedCollections ImportCategories()
        {
            var importCollections = CollectionImporter.ImportCollections();
            Logger.Info($"Imported {importCollections.CollectionNames.Count} collections");
            return importCollections;
        }

        private Dictionary<string, Guid> PrepareCategories(ImportedCollections importCollections,
            ref int addedCategories)
        {
            var db = Api.Database;
            var categoryNameToId = db.Categories.ToDictionary(category => category.Name, category => category.Id);

            foreach (var importedCollectionName in importCollections.CollectionNames.Where(importedCollectionName =>
                         !categoryNameToId.ContainsKey(importedCollectionName)))
            {
                AddCategory(ref addedCategories, importedCollectionName, db, categoryNameToId);
            }

            if (Settings.Settings.EnableSteamFamilyGroupIntegration &&
                Settings.Settings.KeepSteamFamilyCategory &&
                !categoryNameToId.ContainsKey(SteamFamilyGroupCategory))
            {
                AddCategory(ref addedCategories, SteamFamilyGroupCategory, db, categoryNameToId);
            }

            return categoryNameToId;
        }

        private static void AddCategory(ref int addedCategories, string importedCollectionName, IGameDatabaseAPI db,
            Dictionary<string, Guid> categoryNameToId)
        {
            Logger.Info($"Adding new category: {importedCollectionName}");
            db.Categories.Add(new Category(importedCollectionName));

            var category = db.Categories.FirstOrDefault(c => c.Name == importedCollectionName);
            if (category != null)
            {
                categoryNameToId.Add(category.Name, category.Id);
                addedCategories++;
            }
            else
            {
                throw new Exception("Failed to add new category");
            }
        }

        private void ModifyGames(List<Guid> gameIds, ImportedCollections importedCategories,
            Dictionary<string, Guid> categoryNameToId, ref int changedGames)
        {
            var db = Api.Database;
            foreach (var game in db.Games)
            {
                if (!IsSupported(game) || (gameIds != null && !gameIds.Contains(game.Id)))
                {
                    continue;
                }

                importedCategories.GameToCollection.TryGetValue(game.GameId, out var collectionNames);
                if (collectionNames == null)
                {
                    collectionNames = new List<string>();
                }

                var categoryIds = new HashSet<Guid>();
                foreach (var collectionName in collectionNames)
                {
                    if (!categoryNameToId.TryGetValue(collectionName, out var categoryId))
                    {
                        throw new Exception($"Failed to find category for {collectionName}!");
                    }

                    categoryIds.Add(categoryId);
                }

                if (Settings.Settings.EnableSteamFamilyGroupIntegration && Settings.Settings.KeepSteamFamilyCategory &&
                    game.PluginId == SteamFamilyGroupPluginId)
                {
                    if (!categoryNameToId.TryGetValue(SteamFamilyGroupCategory, out var categoryId))
                    {
                        throw new Exception($"Failed to find category for {SteamFamilyGroupCategory}!");
                    }

                    categoryIds.Add(categoryId);
                }

                var gameCategoryIds = game.CategoryIds ?? new List<Guid>();
                if (categoryIds.Count == gameCategoryIds.Count && categoryIds.SetEquals(gameCategoryIds))
                {
                    continue;
                }

                Logger.Info($"Changing categories for {game.Name} (steam app id: {game.GameId})");
                game.CategoryIds = categoryIds.ToList();
                db.Games.Update(game);

                changedGames++;
            }
        }

        private bool IsSupported(Game game)
        {
            return game.PluginId == SteamPluginId || (Settings.Settings.EnableSteamFamilyGroupIntegration &&
                                                      game.PluginId == SteamFamilyGroupPluginId);
        }

        private static string FormatSuccessMessage(int addedCategories, int changedGames, string messagePrefixKey)
        {
            var stringBuilder = new StringBuilder();
            stringBuilder.Append(ResourceProvider.GetString(messagePrefixKey));
            if (addedCategories <= 0 && changedGames <= 0)
            {
                stringBuilder.Append(" ");
                stringBuilder.Append(ResourceProvider.GetString("LOC_Yalgrin_SteamCollectionImporter_NoChanges"));
            }
            else
            {
                if (addedCategories > 0)
                {
                    stringBuilder.Append(" ");
                    stringBuilder.Append(string.Format(
                        ResourceProvider.GetString("LOC_Yalgrin_SteamCollectionImporter_AddedNumberOfCollections"),
                        addedCategories));
                }

                if (changedGames > 0)
                {
                    stringBuilder.Append(" ");
                    stringBuilder.Append(string.Format(
                        ResourceProvider.GetString("LOC_Yalgrin_SteamCollectionImporter_ChangedNumberOfGames"),
                        changedGames));
                }
            }

            var messageBoxText = stringBuilder.ToString();
            return messageBoxText;
        }

        private string GetLocalizedString(string key)
        {
            return Api.Resources.GetString(key);
        }

        public override void OnGameInstalled(OnGameInstalledEventArgs args)
        {
            //not used
        }

        public override void OnGameStarted(OnGameStartedEventArgs args)
        {
            //not used
        }

        public override void OnGameStarting(OnGameStartingEventArgs args)
        {
            //not used
        }

        public override void OnGameStopped(OnGameStoppedEventArgs args)
        {
            //not used
        }

        public override void OnGameUninstalled(OnGameUninstalledEventArgs args)
        {
            //not used
        }

        public override void OnApplicationStarted(OnApplicationStartedEventArgs args)
        {
            //not used
        }

        public override void OnApplicationStopped(OnApplicationStoppedEventArgs args)
        {
            //not used
        }
    }
}