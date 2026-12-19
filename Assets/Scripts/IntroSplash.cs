using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;

namespace AetherOutpost.Core
{
    /// <summary>
    /// Собственная заставка при запуске игры (один раз за запуск приложения).
    /// Текст по центру плавно появляется, медленно увеличивается, перекрашивается из белого в красный и исчезает;
    /// затем весь экран заставки плавно растворяется и открывает меню.
    /// Пока заставка идёт, MainMenuController не показывает панели и не запускает музыку меню
    /// (а звуки меню тем временем спокойно загружаются).
    ///
    /// Размещение: отдельный Canvas (Screen Space - Overlay, Sort Order выше меню, например 100) в сцене MainMenu:
    ///   IntroSplash (Canvas + CanvasGroup + этот скрипт)
    ///     ├─ Background (Image, чёрный, растянут на весь экран)
    ///     ├─ MainText   (TextMeshPro, по центру)
    ///     └─ SubText    (TextMeshPro, необязательно — вторая строка под основной)
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(CanvasGroup))]
    public sealed class IntroSplash : MonoBehaviour
    {
        /// <summary>Заставка сейчас на экране.</summary>
        public static bool IsPlaying { get; private set; }

        private static bool hasPlayedThisSession;

        [Header("Тексты")]
        [SerializeField] private TMP_Text mainText;
        [Tooltip("Необязательно: вторая строка (автор, учебное заведение, год).")]
        [SerializeField] private TMP_Text subText;
        [SerializeField, TextArea(1, 3)] private string mainMessage = "Разработано в рамках курсовой работы";
        [SerializeField, TextArea(1, 3)] private string subMessage = "Aether Outpost";

        [Header("Тайминг (секунды)")]
        [SerializeField, Min(0f)] private float startDelay = 0.4f;
        [Tooltip("Полная жизнь текста: появление → рост → исчезновение.")]
        [SerializeField, Min(0.5f)] private float textDuration = 3.6f;
        [SerializeField, Range(0.05f, 0.5f)] private float fadeInPortion = 0.3f;
        [SerializeField, Range(0.05f, 0.5f)] private float fadeOutPortion = 0.3f;
        [Tooltip("Пауза на чёрном после исчезновения текста.")]
        [SerializeField, Min(0f)] private float holdAfterText = 0.25f;
        [Tooltip("Растворение всего экрана заставки в меню.")]
        [SerializeField, Min(0.05f)] private float screenFadeOut = 0.7f;

        [Header("Анимация текста")]
        [SerializeField, Min(0.1f)] private float scaleFrom = 0.85f;
        [SerializeField, Min(0.1f)] private float scaleTo = 1.15f;
        [SerializeField] private Color colorFrom = Color.white;
        [SerializeField] private Color colorTo = new Color(0.85f, 0.05f, 0.05f, 1f);
        [Tooltip("Вторая строка появляется чуть позже основной (доля длительности).")]
        [SerializeField, Range(0f, 0.4f)] private float subTextDelayPortion = 0.12f;

        [Header("Прочее")]
        [Tooltip("Тап по экрану пропускает заставку.")]
        [SerializeField] private bool allowSkip = true;
        [Tooltip("Показывать заставку и при запуске в редакторе (Play).")]
        [SerializeField] private bool playInEditor = true;

        private CanvasGroup canvasGroup;
        private bool skipRequested;

        // Сброс статики при каждом запуске Play в редакторе (если перезагрузка домена отключена).
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            hasPlayedThisSession = false;
            IsPlaying = false;
        }

        private void Awake()
        {
            canvasGroup = GetComponent<CanvasGroup>();

            bool skipInEditor = Application.isEditor && !playInEditor;
            if (hasPlayedThisSession || skipInEditor)
            {
                // Меню загружается повторно (возврат из AR-сцены) — заставка уже была.
                hasPlayedThisSession = true;
                IsPlaying = false;
                gameObject.SetActive(false);
                return;
            }

            hasPlayedThisSession = true;
            IsPlaying = true;

            canvasGroup.alpha = 1f;
            canvasGroup.blocksRaycasts = true;
            canvasGroup.interactable = false;

            Prepare(mainText, mainMessage);
            Prepare(subText, subMessage);
        }

        private void OnDisable()
        {
            IsPlaying = false;
        }

        private IEnumerator Start()
        {
            yield return Wait(startDelay);

            float elapsed = 0f;
            while (elapsed < textDuration && !skipRequested)
            {
                elapsed += Time.unscaledDeltaTime;
                float t = Mathf.Clamp01(elapsed / textDuration);

                Animate(mainText, t);

                if (subText != null)
                {
                    float subT = Mathf.Clamp01((t - subTextDelayPortion) / Mathf.Max(0.01f, 1f - subTextDelayPortion));
                    Animate(subText, subT);
                }

                CheckSkip();
                yield return null;
            }

            HideText(mainText);
            HideText(subText);

            if (!skipRequested)
            {
                yield return Wait(holdAfterText);
            }

            // Экран заставки растворяется, открывая меню. Меню начинает появляться одновременно.
            IsPlaying = false;
            canvasGroup.blocksRaycasts = false;

            float fade = 0f;
            float duration = skipRequested ? Mathf.Min(0.3f, screenFadeOut) : screenFadeOut;
            while (fade < duration)
            {
                fade += Time.unscaledDeltaTime;
                float t = Mathf.Clamp01(fade / duration);
                canvasGroup.alpha = 1f - t * t * (3f - 2f * t);
                yield return null;
            }

            canvasGroup.alpha = 0f;
            gameObject.SetActive(false);
        }

        /// <summary>
        /// t 0..1: прозрачность (появление → удержание → исчезновение), масштаб растёт всё время,
        /// цвет плавно уходит из белого в красный.
        /// </summary>
        private void Animate(TMP_Text text, float t)
        {
            if (text == null)
            {
                return;
            }

            float alpha;
            if (t < fadeInPortion)
            {
                alpha = Smooth(t / fadeInPortion);
            }
            else if (t > 1f - fadeOutPortion)
            {
                alpha = 1f - Smooth((t - (1f - fadeOutPortion)) / fadeOutPortion);
            }
            else
            {
                alpha = 1f;
            }

            float eased = Smooth(t);
            Color color = Color.Lerp(colorFrom, colorTo, eased);
            color.a *= alpha;
            text.color = color;

            float scale = Mathf.Lerp(scaleFrom, scaleTo, 1f - (1f - t) * (1f - t)); // ease-out: рост замедляется
            text.rectTransform.localScale = new Vector3(scale, scale, 1f);
        }

        private void Prepare(TMP_Text text, string message)
        {
            if (text == null)
            {
                return;
            }

            if (!string.IsNullOrEmpty(message))
            {
                text.text = message;
            }

            text.gameObject.SetActive(!string.IsNullOrEmpty(text.text));
            Color start = colorFrom;
            start.a = 0f;
            text.color = start;
            text.rectTransform.localScale = new Vector3(scaleFrom, scaleFrom, 1f);
            text.raycastTarget = false;
        }

        private static void HideText(TMP_Text text)
        {
            if (text != null)
            {
                Color color = text.color;
                color.a = 0f;
                text.color = color;
            }
        }

        private IEnumerator Wait(float seconds)
        {
            float elapsed = 0f;
            while (elapsed < seconds && !skipRequested)
            {
                elapsed += Time.unscaledDeltaTime;
                CheckSkip();
                yield return null;
            }
        }

        private void CheckSkip()
        {
            if (!allowSkip || skipRequested)
            {
                return;
            }

            Pointer pointer = Pointer.current;
            if (pointer != null && pointer.press.wasPressedThisFrame)
            {
                skipRequested = true;
            }
        }

        private static float Smooth(float t)
        {
            t = Mathf.Clamp01(t);
            return t * t * (3f - 2f * t);
        }
    }
}
