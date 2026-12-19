using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.UI;

namespace AetherOutpost.Core
{
    /// <summary>
    /// Громкость Master, SFX и Music передаётся в AudioMixer в децибелах.
    /// Радиус хранится в метрах. При загрузке AR-сцены он определяет размеры поля.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SettingsManager : MonoBehaviour
    {
        public const string MasterVolumeParameter = "MasterVolume";
        public const string SfxVolumeParameter = "SFXVolume";
        public const string MusicVolumeParameter = "MusicVolume";

        private const string MasterVolumeKey = "AetherOutpost.Settings.MasterVolume";
        private const string SfxVolumeKey = "AetherOutpost.Settings.SFXVolume";
        private const string MusicVolumeKey = "AetherOutpost.Settings.MusicVolume";
        private const string FieldRadiusKey = "AetherOutpost.Settings.FieldRadiusMeters";

        private const float MinLinearVolume = 0.0001f;
        private const float MinDecibels = -80f;

        public const float DefaultMasterVolume = 1f;
        public const float DefaultSfxVolume = 1f;
        public const float DefaultMusicVolume = 1f;

        /// <summary>
        /// Общее усиление всей игры: +20% громкости = 20·log10(1.2) ≈ +1.58 dB на группе Master.
        /// Ползунок Master = 100% → +1.58 dB; ниже — пропорционально тише. 0 → полная тишина.
        /// </summary>
        public const float GlobalBoostDecibels = 1.58f;

        private const string SettingsVersionKey = "AetherOutpost.Settings.Version";
        private const int CurrentSettingsVersion = 2;
        private const float OldDefaultMusicVolume = 0.8f;

        [Header("Audio Mixer")]
        [Tooltip("Если пусто — берётся AudioMixer из GameManager.")]
        [SerializeField] private AudioMixer audioMixer;

        [Header("Sliders")]
        [SerializeField] private Slider masterSlider;
        [SerializeField] private Slider sfxSlider;
        [SerializeField] private Slider musicSlider;

        [Header("Value Labels (необязательно)")]
        [SerializeField] private TMP_Text masterValueLabel;
        [SerializeField] private TMP_Text sfxValueLabel;
        [SerializeField] private TMP_Text musicValueLabel;

        [Header("Радиус защитного поля")]
        [SerializeField] private Slider fieldRadiusSlider;
        [SerializeField] private TMP_Text fieldRadiusValueLabel;

        private bool hasUnsavedChanges;

        public float MasterVolume => masterSlider != null ? masterSlider.value : LoadVolume(MasterVolumeKey, DefaultMasterVolume);
        public float SfxVolume => sfxSlider != null ? sfxSlider.value : LoadVolume(SfxVolumeKey, DefaultSfxVolume);
        public float MusicVolume => musicSlider != null ? musicSlider.value : LoadVolume(MusicVolumeKey, DefaultMusicVolume);
        public float FieldRadiusMeters => fieldRadiusSlider != null ? fieldRadiusSlider.value : LoadFieldGeometry().Radius;

        public static FieldGeometry LoadFieldGeometry()
        {
            return new FieldGeometry(PlayerPrefs.GetFloat(FieldRadiusKey, FieldGeometry.BaseRadius));
        }

        #region Unity Lifecycle

        private void Awake()
        {
            ConfigureSlider(masterSlider);
            ConfigureSlider(sfxSlider);
            ConfigureSlider(musicSlider);
            if (fieldRadiusSlider != null)
            {
                fieldRadiusSlider.wholeNumbers = false;
                fieldRadiusSlider.minValue = FieldGeometry.MinRadius;
                fieldRadiusSlider.maxValue = FieldGeometry.BaseRadius;
            }
        }

        private void OnEnable()
        {
            ResolveMixer();
            RefreshSlidersFromSavedValues();

            if (masterSlider != null) masterSlider.onValueChanged.AddListener(OnMasterChanged);
            if (sfxSlider != null) sfxSlider.onValueChanged.AddListener(OnSfxChanged);
            if (musicSlider != null) musicSlider.onValueChanged.AddListener(OnMusicChanged);
            if (fieldRadiusSlider != null) fieldRadiusSlider.onValueChanged.AddListener(OnFieldRadiusChanged);
        }

        private void Start()
        {
            // AudioMixer.SetFloat не срабатывает в Awake — применяем в Start.
            ResolveMixer();
            ApplySavedVolumes(audioMixer);
        }

        private void OnDisable()
        {
            if (masterSlider != null) masterSlider.onValueChanged.RemoveListener(OnMasterChanged);
            if (sfxSlider != null) sfxSlider.onValueChanged.RemoveListener(OnSfxChanged);
            if (musicSlider != null) musicSlider.onValueChanged.RemoveListener(OnMusicChanged);
            if (fieldRadiusSlider != null) fieldRadiusSlider.onValueChanged.RemoveListener(OnFieldRadiusChanged);

            SaveIfDirty();
        }

        private void OnApplicationPause(bool pauseStatus)
        {
            if (pauseStatus)
            {
                SaveIfDirty();
            }
        }

        #endregion

        #region Public API

        /// <summary>
        /// Применяет сохранённые значения громкости к микшеру. Вызывается GameManager при старте игры,
        /// чтобы громкость была верной в любой сцене, даже если меню настроек не открывалось.
        /// </summary>
        public static void ApplySavedVolumes(AudioMixer mixer)
        {
            if (mixer == null)
            {
                return;
            }

            MigrateSavedSettings();
            SetMixerVolume(mixer, MasterVolumeParameter, LoadVolume(MasterVolumeKey, DefaultMasterVolume));
            SetMixerVolume(mixer, SfxVolumeParameter, LoadVolume(SfxVolumeKey, DefaultSfxVolume));
            SetMixerVolume(mixer, MusicVolumeParameter, LoadVolume(MusicVolumeKey, DefaultMusicVolume));
        }

        /// <summary>
        /// Перевод линейной громкости 0..1 в децибелы для AudioMixer (0 → -80 dB, 1 → 0 dB).
        /// </summary>
        public static float LinearToDecibels(float linear)
        {
            if (linear <= MinLinearVolume)
            {
                return MinDecibels;
            }

            return Mathf.Max(MinDecibels, Mathf.Log10(linear) * 20f);
        }

        public void SetMasterVolume(float linear)
        {
            ApplyVolume(MasterVolumeParameter, MasterVolumeKey, linear, masterValueLabel);
        }

        public void SetSfxVolume(float linear)
        {
            ApplyVolume(SfxVolumeParameter, SfxVolumeKey, linear, sfxValueLabel);
        }

        public void SetMusicVolume(float linear)
        {
            ApplyVolume(MusicVolumeParameter, MusicVolumeKey, linear, musicValueLabel);
        }

        /// <summary>
        /// Кнопка «По умолчанию» (необязательная).
        /// </summary>
        public void ResetToDefaults()
        {
            SetSliderValue(masterSlider, DefaultMasterVolume);
            SetSliderValue(sfxSlider, DefaultSfxVolume);
            SetSliderValue(musicSlider, DefaultMusicVolume);

            SetMasterVolume(DefaultMasterVolume);
            SetSfxVolume(DefaultSfxVolume);
            SetMusicVolume(DefaultMusicVolume);
            SetSliderValue(fieldRadiusSlider, FieldGeometry.BaseRadius);
            OnFieldRadiusChanged(FieldGeometry.BaseRadius);

            SaveIfDirty();
        }

        /// <summary>
        /// Сохранить изменения на диск (вызывается автоматически при закрытии панели).
        /// </summary>
        public void SaveIfDirty()
        {
            if (!hasUnsavedChanges)
            {
                return;
            }

            PlayerPrefs.Save();
            hasUnsavedChanges = false;
        }

        #endregion

        #region Internals

        private void OnMasterChanged(float value) => SetMasterVolume(value);
        private void OnSfxChanged(float value) => SetSfxVolume(value);
        private void OnMusicChanged(float value) => SetMusicVolume(value);

        private void OnFieldRadiusChanged(float meters)
        {
            PlayerPrefs.SetFloat(FieldRadiusKey, meters);
            hasUnsavedChanges = true;
            UpdateFieldRadiusLabel(meters);
        }

        private void UpdateFieldRadiusLabel(float meters)
        {
            if (fieldRadiusValueLabel != null)
            {
                fieldRadiusValueLabel.text = meters.ToString("0.##", CultureInfo.InvariantCulture).Replace('.', ',') + " м";
            }
        }

        private void ResolveMixer()
        {
            if (audioMixer == null && GameManager.Instance != null)
            {
                audioMixer = GameManager.Instance.AudioMixer;
            }
        }

        private void RefreshSlidersFromSavedValues()
        {
            MigrateSavedSettings();

            float master = LoadVolume(MasterVolumeKey, DefaultMasterVolume);
            float sfx = LoadVolume(SfxVolumeKey, DefaultSfxVolume);
            float music = LoadVolume(MusicVolumeKey, DefaultMusicVolume);

            SetSliderValue(masterSlider, master);
            SetSliderValue(sfxSlider, sfx);
            SetSliderValue(musicSlider, music);
            SetSliderValue(fieldRadiusSlider, LoadFieldGeometry().Radius);

            UpdateLabel(masterValueLabel, master);
            UpdateLabel(sfxValueLabel, sfx);
            UpdateLabel(musicValueLabel, music);
            UpdateFieldRadiusLabel(FieldRadiusMeters);
        }

        private void ApplyVolume(string mixerParameter, string prefsKey, float linear, TMP_Text label)
        {
            float clamped = Mathf.Clamp01(linear);

            SetMixerVolume(audioMixer, mixerParameter, clamped);
            PlayerPrefs.SetFloat(prefsKey, clamped);
            hasUnsavedChanges = true;

            UpdateLabel(label, clamped);
        }

        private static void SetMixerVolume(AudioMixer mixer, string parameter, float linear)
        {
            if (mixer == null)
            {
                return;
            }

            float decibels = LinearToDecibels(linear);
            if (parameter == MasterVolumeParameter && linear > MinLinearVolume)
            {
                decibels += GlobalBoostDecibels;
            }

            if (!mixer.SetFloat(parameter, decibels))
            {
                Debug.LogWarning($"[SettingsManager] Exposed-параметр '{parameter}' не найден в AudioMixer '{mixer.name}'.");
            }
        }

        /// <summary>
        /// Однократно: старая громкость музыки по умолчанию (80%) → новая (100%).
        /// Если игрок сам выставлял другое значение — оно не трогается.
        /// </summary>
        private static void MigrateSavedSettings()
        {
            if (PlayerPrefs.GetInt(SettingsVersionKey, 1) >= CurrentSettingsVersion)
            {
                return;
            }

            if (PlayerPrefs.HasKey(MusicVolumeKey) &&
                Mathf.Abs(PlayerPrefs.GetFloat(MusicVolumeKey) - OldDefaultMusicVolume) < 0.001f)
            {
                PlayerPrefs.DeleteKey(MusicVolumeKey);
            }

            PlayerPrefs.SetInt(SettingsVersionKey, CurrentSettingsVersion);
            PlayerPrefs.Save();
        }

        private static float LoadVolume(string key, float defaultValue)
        {
            return Mathf.Clamp01(PlayerPrefs.GetFloat(key, defaultValue));
        }

        private static void ConfigureSlider(Slider slider)
        {
            if (slider == null)
            {
                return;
            }

            slider.minValue = 0f;
            slider.maxValue = 1f;
            slider.wholeNumbers = false;
        }

        private static void SetSliderValue(Slider slider, float value)
        {
            if (slider != null)
            {
                slider.SetValueWithoutNotify(value);
            }
        }

        private static void UpdateLabel(TMP_Text label, float linear)
        {
            if (label != null)
            {
                label.text = $"{Mathf.RoundToInt(linear * 100f)}%";
            }
        }

        #endregion
    }
}
