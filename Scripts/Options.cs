using System;
using System.Text;
using Newtonsoft.Json;
using PugMod;
using UnityEngine;

namespace SimpleAutoFish
{
    internal static class AutoFishOptions
    {
        private const string FILE_PATH = AutoFishMod.MOD_NAME + "/Options.json";
        internal const float MIN_CAST_POWER = 0.15f;
        internal const float MAX_CAST_POWER = 0.95f;

        private static OptionsData _data = new OptionsData();
        private static KeyCode _parsedToggleKey = KeyCode.F8;

        internal static bool EnabledByDefault
        {
            get => _data.EnabledByDefault;
            set
            {
                if (_data.EnabledByDefault == value)
                    return;
                _data.EnabledByDefault = value;
                SaveAndApply();
            }
        }

        internal static KeyCode ToggleKeyCode
        {
            get => _parsedToggleKey;
            set
            {
                if (_parsedToggleKey == value && string.Equals(_data.ToggleKey, value.ToString(), StringComparison.OrdinalIgnoreCase))
                    return;
                _parsedToggleKey = value;
                _data.ToggleKey = value.ToString();
                SaveAndApply();
            }
        }

        internal static bool AutoRecast
        {
            get => _data.AutoRecast;
            set
            {
                if (_data.AutoRecast == value)
                    return;
                _data.AutoRecast = value;
                SaveAndApply();
            }
        }

        internal static bool MatchManualCastDistance
        {
            get => _data.MatchManualCastDistance;
            set
            {
                if (_data.MatchManualCastDistance == value)
                    return;
                _data.MatchManualCastDistance = value;
                SaveAndApply();
            }
        }

        internal static float DefaultCastPower
        {
            get => _data.DefaultCastPower;
            set
            {
                float clamped = Mathf.Round(Mathf.Clamp(value, MIN_CAST_POWER, MAX_CAST_POWER) * 100f) / 100f;
                if (Mathf.Approximately(_data.DefaultCastPower, clamped))
                    return;
                _data.DefaultCastPower = clamped;
                SaveAndApply();
            }
        }

        internal static bool ShowChatMessages
        {
            get => _data.ShowChatMessages;
            set
            {
                if (_data.ShowChatMessages == value)
                    return;
                _data.ShowChatMessages = value;
                SaveAndApply();
            }
        }

        internal static bool KeepFishingInBackground
        {
            get => _data.KeepFishingInBackground;
            set
            {
                if (_data.KeepFishingInBackground == value)
                    return;
                _data.KeepFishingInBackground = value;
                SaveAndApply();
            }
        }

        internal static void Load()
        {
            try
            {
                if (!API.ConfigFilesystem.FileExists(FILE_PATH))
                {
                    _data = new OptionsData();
                    Sanitize();
                    Save();
                    return;
                }

                byte[] bytes = API.ConfigFilesystem.Read(FILE_PATH);
                string json = Encoding.UTF8.GetString(bytes);
                OptionsData loaded = JsonConvert.DeserializeObject<OptionsData>(json);
                _data = loaded ?? new OptionsData();
                Sanitize();
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[{AutoFishMod.MOD_NAME}] Failed to load Options.json, using defaults: {ex.Message}");
                _data = new OptionsData();
                Sanitize();
                Save();
            }
        }

        internal static void ResetToDefaults()
        {
            _data = new OptionsData();
            Sanitize();
            Save();
            AutoFishMod.ApplyOptions(applyStartupEnabled: true);
            AutoFishMenu.RefreshAllOptions();
        }

        private static void Sanitize()
        {
            _data.DefaultCastPower = Mathf.Round(Mathf.Clamp(_data.DefaultCastPower, MIN_CAST_POWER, MAX_CAST_POWER) * 100f) / 100f;

            if (string.IsNullOrWhiteSpace(_data.ToggleKey) || !Enum.TryParse(_data.ToggleKey.Trim(), true, out _parsedToggleKey))
            {
                Debug.LogWarning($"[{AutoFishMod.MOD_NAME}] Invalid ToggleKey '{_data.ToggleKey}', falling back to F8.");
                _parsedToggleKey = KeyCode.F8;
                _data.ToggleKey = KeyCode.F8.ToString();
            }
            else
            {
                _data.ToggleKey = _parsedToggleKey.ToString();
            }
        }

        private static void SaveAndApply()
        {
            Save();
            AutoFishMod.ApplyOptions(applyStartupEnabled: false);
        }

        internal static void Save()
        {
            try
            {
                if (!API.ConfigFilesystem.DirectoryExists(AutoFishMod.MOD_NAME))
                {
                    API.ConfigFilesystem.CreateDirectory(AutoFishMod.MOD_NAME);
                }

                string json = JsonConvert.SerializeObject(_data, Formatting.Indented);
                API.ConfigFilesystem.Write(FILE_PATH, Encoding.UTF8.GetBytes(json));
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[{AutoFishMod.MOD_NAME}] Failed to save Options.json: {ex.Message}");
            }
        }

        private sealed class OptionsData
        {
            public bool EnabledByDefault { get; set; } = true;
            public string ToggleKey { get; set; } = "F8";
            public bool AutoRecast { get; set; } = true;
            public bool MatchManualCastDistance { get; set; } = true;
            public float DefaultCastPower { get; set; } = 0.55f;
            public bool ShowChatMessages { get; set; } = true;
            public bool KeepFishingInBackground { get; set; } = true;
        }
    }
}
