using System.Collections.Generic;
using Playnite.SDK;
using Playnite.SDK.Data;

namespace SteamCollectionImporter.Settings
{
    public class SteamCollectionImporterSettings : ObservableObject
    {
        private bool _enableSteamFamilyGroupIntegration = false;
        private bool _keepSteamFamilyCategory = false;
        private bool _importOnLibraryUpdate = false;

        public bool EnableSteamFamilyGroupIntegration
        {
            get => _enableSteamFamilyGroupIntegration;
            set => SetValue(ref _enableSteamFamilyGroupIntegration, value);
        }

        public bool KeepSteamFamilyCategory
        {
            get => _keepSteamFamilyCategory;
            set => SetValue(ref _keepSteamFamilyCategory, value);
        }

        public bool ImportOnLibraryUpdate
        {
            get => _importOnLibraryUpdate;
            set => SetValue(ref _importOnLibraryUpdate, value);
        }
    }

    public class SteamCollectionImporterViewModel : ObservableObject, ISettings
    {
        private readonly SteamCollectionImporter _plugin;
        private SteamCollectionImporterSettings EditingClone { get; set; }

        private SteamCollectionImporterSettings _settings;

        public SteamCollectionImporterSettings Settings
        {
            get => _settings;
            private set
            {
                _settings = value;
                OnPropertyChanged();
            }
        }


        public SteamCollectionImporterViewModel(SteamCollectionImporter plugin)
        {
            this._plugin = plugin;

            var savedSettings = plugin.LoadPluginSettings<SteamCollectionImporterSettings>();

            Settings = savedSettings ?? new SteamCollectionImporterSettings();
        }

        public void BeginEdit()
        {
            EditingClone = Serialization.GetClone(Settings);
        }

        public void CancelEdit()
        {
            Settings = EditingClone;
        }

        public void EndEdit()
        {
            _plugin.SavePluginSettings(Settings);
            OnPropertyChanged();
        }

        public bool VerifySettings(out List<string> errors)
        {
            errors = new List<string>();
            return true;
        }
    }
}