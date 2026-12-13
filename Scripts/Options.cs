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
        private const string BACKUP_FILE_PATH = AutoFishMod.MOD_NAME + "/Options.json.bak";

        internal const KeyCode DEFAULT_TOGGLE_KEY = KeyCode.F8;
        internal const float MIN_CAST_POWER = 0.15f;
        internal const float MAX_CAST_POWER = 0.95f;
        internal const float DEFAULT_CAST_POWER = 0.55f;

        private static OptionsData _data = new OptionsData();
        private static KeyCode _parsedToggleKey = DEFAULT_TOGGLE_KEY;

        internal static bool EnabledByDefault
        {
            get => _data.EnabledByDefault;
            set
            {
                if (_data.EnabledByDefault == value)
                    return;
                _data.EnabledByDefault = value;
                Save();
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
                Save();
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
                Save();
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
                Save();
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
                Save();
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
                Save();
            }
        }

        internal static void Load()
        {
            byte[] rawBytes = null;
            try
            {
                if (!API.ConfigFilesystem.FileExists(FILE_PATH))
                {
                    _data = new OptionsData();
                    Sanitize();
                    Save();
                    return;
                }

                rawBytes = API.ConfigFilesystem.Read(FILE_PATH);
                string json = Encoding.UTF8.GetString(rawBytes);
                OptionsData loaded = JsonConvert.DeserializeObject<OptionsData>(json);
                _data = loaded ?? new OptionsData();
                Sanitize();
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[{AutoFishMod.MOD_NAME}] Failed to load Options.json, backing up to Options.json.bak and using defaults: {ex.Message}");
                if (rawBytes != null && rawBytes.Length > 0)
                {
                    TryWriteBackup(rawBytes);
                }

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
            AutoFishMenu.RefreshAllOptions();
        }

        private static void Sanitize()
        {
            _data.DefaultCastPower = Mathf.Round(Mathf.Clamp(_data.DefaultCastPower, MIN_CAST_POWER, MAX_CAST_POWER) * 100f) / 100f;

            if (string.IsNullOrWhiteSpace(_data.ToggleKey)
                || !Enum.TryParse(_data.ToggleKey.Trim(), true, out KeyCode parsedKey)
                || !Enum.IsDefined(typeof(KeyCode), parsedKey))
            {
                Debug.LogWarning($"[{AutoFishMod.MOD_NAME}] Invalid ToggleKey '{_data.ToggleKey}', falling back to {DEFAULT_TOGGLE_KEY}.");
                _parsedToggleKey = DEFAULT_TOGGLE_KEY;
                _data.ToggleKey = DEFAULT_TOGGLE_KEY.ToString();
            }
            else
            {
                _parsedToggleKey = parsedKey;
                _data.ToggleKey = _parsedToggleKey.ToString();
            }
        }

        private static void TryWriteBackup(byte[] rawBytes)
        {
            try
            {
                if (!API.ConfigFilesystem.DirectoryExists(AutoFishMod.MOD_NAME))
                {
                    API.ConfigFilesystem.CreateDirectory(AutoFishMod.MOD_NAME);
                }

                API.ConfigFilesystem.Write(BACKUP_FILE_PATH, rawBytes);
            }
            catch (Exception backupEx)
            {
                Debug.LogWarning($"[{AutoFishMod.MOD_NAME}] Failed to back up Options.json: {backupEx.Message}");
            }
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
            public string ToggleKey { get; set; } = DEFAULT_TOGGLE_KEY.ToString();
            public bool AutoRecast { get; set; } = true;
            public bool MatchManualCastDistance { get; set; } = true;
            public float DefaultCastPower { get; set; } = DEFAULT_CAST_POWER;
            public bool ShowChatMessages { get; set; } = true;
        }
    }
}
