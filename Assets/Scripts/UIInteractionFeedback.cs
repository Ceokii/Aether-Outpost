using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.UI;

namespace AetherOutpost.Core
{
    /// <summary>
    /// Вешается на корень Canvas (MenuCanvas, ARCanvas). При старте находит ВСЕ кнопки, слайдеры и
    /// переключатели внутри (включая выключенные панели) и:
    ///  • добавляет SFX №1 на нажатие ЛЮБОЙ кнопки / переключателя (кроме «тихих», например «Вспышки»);
    ///  • добавляет SFX №1 на изменение слайдера (с ограничением частоты);
    ///  • добавляет слабое мерцание (UIFlicker) всем кнопкам;
    ///  • добавляет анимацию появления/исчезновения (UIButtonAppear) всем кнопкам.
    /// Сам клип SFX №1 назначается ОДИН раз в GameAudio (префаб GameManager), здесь его выбирать не нужно.
    /// Звук идёт через постоянный источник (DontDestroyOnLoad) в группу SFX — не обрывается при смене сцены.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class UIInteractionFeedback : MonoBehaviour
    {
        [Header("SFX №1 (клип — в GameAudio)")]
        [SerializeField, Range(0f, 1f)] private float volume = 0.8f;
        [Tooltip("Минимальный интервал между щелчками слайдера, секунды.")]
        [SerializeField, Range(0.02f, 0.5f)] private float sliderTickInterval = 0.07f;
        [Tooltip("Разброс высоты тона SFX №1 на слайдере (0 — всегда одинаковый звук).")]
        [SerializeField, Range(0f, 0.5f)] private float sliderPitchRange = 0.15f;

        [Header("Button Flicker")]
        [SerializeField] private bool addFlickerToButtons = true;
        [SerializeField, Range(0.5f, 1f)] private float flickerMinAlpha = 0.88f;
        [SerializeField, Range(0.5f, 30f)] private float flickerFrequency = 6f;
        [SerializeField, Range(0f, 3f)] private float flickerDropoutsPerSecond = 0.15f;

        [Header("Button Appear / Disappear")]
        [Tooltip("Анимация появления/исчезновения всех кнопок (1.0 с: прозрачность + масштаб от нуля).")]
        [SerializeField] private bool addAppearAnimationToButtons = true;
        [SerializeField, Range(0.05f, 3f)] private float appearDuration = UIButtonAppear.DefaultDuration;
        [SerializeField, Range(0.05f, 3f)] private float disappearDuration = UIButtonAppear.DefaultDuration;

        [Header("Exclusions")]
        [Tooltip("Дополнительные кнопки без SFX №1. «Вспышка» регистрируется сама (FlashController).")]
        [SerializeField] private Button[] silentButtons = Array.Empty<Button>();
        [Tooltip("Элементы без мерцания.")]
        [SerializeField] private Selectable[] noFlicker = Array.Empty<Selectable>();

        private static readonly HashSet<Button> RegisteredSilentButtons = new HashSet<Button>();

        private readonly HashSet<Selectable> processed = new HashSet<Selectable>();
        private readonly HashSet<Button> localSilentButtons = new HashSet<Button>();
        private float lastSliderTickTime = -1f;

        private void Awake()
        {
            Rescan();
        }

        /// <summary>
        /// Кнопка без SFX №1 (у неё свой звук). Проверяется в момент нажатия — порядок Awake не важен.
        /// </summary>
        public static void RegisterSilentButton(Button button)
        {
            if (button != null)
            {
                RegisteredSilentButtons.Add(button);
            }
        }

        /// <summary>
        /// Повторный поиск элементов (если UI создаётся из кода позже).
        /// </summary>
        public void Rescan()
        {
            localSilentButtons.UnionWith(silentButtons);
            var skipFlicker = new HashSet<Selectable>(noFlicker);

            foreach (Button button in GetComponentsInChildren<Button>(true))
            {
                if (!processed.Add(button))
                {
                    continue;
                }

                Button captured = button;
                button.onClick.AddListener(() => OnButtonClicked(captured));

                // Мерцание добавляется ПЕРЕД анимацией появления: UIButtonAppear передаёт ему свою прозрачность.
                if (addFlickerToButtons && !skipFlicker.Contains(button) && button.GetComponent<UIFlicker>() == null)
                {
                    UIFlicker flicker = button.gameObject.AddComponent<UIFlicker>();
                    flicker.Configure(flickerMinAlpha, flickerFrequency, flickerDropoutsPerSecond);
                }

                if (addAppearAnimationToButtons && button.GetComponent<UIButtonAppear>() == null)
                {
                    UIButtonAppear appear = button.gameObject.AddComponent<UIButtonAppear>();
                    appear.Configure(appearDuration, disappearDuration);
                }
            }

            foreach (Slider slider in GetComponentsInChildren<Slider>(true))
            {
                if (processed.Add(slider))
                {
                    Slider captured = slider;
                    slider.onValueChanged.AddListener(value => OnSliderChanged(captured, value));
                }
            }

            foreach (Toggle toggle in GetComponentsInChildren<Toggle>(true))
            {
                if (processed.Add(toggle))
                {
                    toggle.onValueChanged.AddListener(_ => PlayClick());
                }
            }
        }

        private void OnButtonClicked(Button button)
        {
            if (button == null || RegisteredSilentButtons.Contains(button) || localSilentButtons.Contains(button))
            {
                return;
            }

            PlayClick();
        }

        private void PlayClick()
        {
            PlaySfx01(1f);
        }

        private void PlaySfx01(float pitch)
        {
            GameAudio audioCenter = GameAudio.Instance;
            if (audioCenter == null)
            {
                return;
            }

            UiAudio.Play(audioCenter.Sfx01ButtonClick, audioCenter.SfxGroup, volume, pitch);
        }

        private void OnSliderChanged(Slider slider, float value)
        {
            float now = Time.unscaledTime;
            if (now - lastSliderTickTime < sliderTickInterval)
            {
                return;
            }

            lastSliderTickTime = now;

            float normalized = Mathf.Approximately(slider.maxValue, slider.minValue)
                ? 0.5f
                : Mathf.InverseLerp(slider.minValue, slider.maxValue, value);

            float pitch = 1f + (normalized - 0.5f) * 2f * sliderPitchRange;
            PlaySfx01(pitch);
        }
    }

    /// <summary>
    /// Постоянный 2D-источник для звуков интерфейса (живёт между сценами).
    /// </summary>
    public static class UiAudio
    {
        private static AudioSource source;

        public static void Play(AudioClip clip, AudioMixerGroup mixerGroup, float volume, float pitch)
        {
            if (clip == null)
            {
                return;
            }

            if (source == null)
            {
                var go = new GameObject("UiAudio");
                UnityEngine.Object.DontDestroyOnLoad(go);
                source = go.AddComponent<AudioSource>();
                source.playOnAwake = false;
                source.spatialBlend = 0f;
                source.loop = false;
            }

            source.outputAudioMixerGroup = mixerGroup;
            source.pitch = pitch;
            source.PlayOneShot(clip, Mathf.Clamp01(volume));
        }
    }
}
