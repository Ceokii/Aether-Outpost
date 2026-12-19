using System.Collections;
using AetherOutpost.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace AetherOutpost.Gameplay
{
    /// <summary>
    /// Финальные экраны с размытым фоном (Module 3.4 — поражение, Module 6.2 — победа).
    /// Фон: снимок экрана, размытый прогрессивным даунсэмплингом на GPU (без собственных шейдеров),
    /// плавно проявляется за 0.5 с.
    /// Поражение: «Девайс уничтожен» + «Начать Заново» / «В Меню».
    /// Победа:    «Расследование завершено» + «Далее» / «В Меню».
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class EndScreenController : MonoBehaviour
    {
        public const float FadeInDuration = 0.5f;
        public const string DefeatTitle = "Девайс уничтожен";
        public const string VictoryTitle = "Расследование завершено";
        public const string RestartLabel = "Начать Заново";
        public const string NextLabel = "Далее";
        public const string MenuLabel = "В Меню";

        private enum ScreenKind
        {
            None,
            Defeat,
            Victory
        }

        [Header("Root")]
        [Tooltip("Корень экрана на весь Canvas с CanvasGroup.")]
        [SerializeField] private CanvasGroup screenGroup;

        [Header("Blur Background")]
        [Tooltip("RawImage на весь экран — сюда выводится размытый снимок.")]
        [SerializeField] private RawImage blurredBackground;
        [Tooltip("Затемнение поверх размытия, 0..1.")]
        [SerializeField, Range(0f, 1f)] private float backgroundDim = 0.3f;
        [Tooltip("Во сколько раз уменьшать снимок (больше — сильнее размытие).")]
        [SerializeField, Range(2, 64)] private int blurDownsample = 8;
        [Tooltip("Дополнительные проходы размытия на маленьком разрешении.")]
        [SerializeField, Range(0, 6)] private int extraBlurPasses = 1;
        [Tooltip("Объекты HUD, скрываемые перед снимком (прицел, тексты, кнопки).")]
        [SerializeField] private GameObject[] hideBeforeCapture;

        [Header("Content")]
        [SerializeField] private TMP_Text titleText;
        [SerializeField] private Button primaryButton;
        [SerializeField] private TMP_Text primaryButtonLabel;
        [SerializeField] private Button menuButton;
        [SerializeField] private TMP_Text menuButtonLabel;

        private RenderTexture blurTexture;
        private ScreenKind currentKind = ScreenKind.None;
        private Coroutine showRoutine;

        public bool IsShowing => currentKind != ScreenKind.None;

        private void Awake()
        {
            if (primaryButton != null) primaryButton.onClick.AddListener(OnPrimaryPressed);
            if (menuButton != null) menuButton.onClick.AddListener(OnMenuPressed);

            HideImmediate();
        }

        private void OnDestroy()
        {
            if (primaryButton != null) primaryButton.onClick.RemoveListener(OnPrimaryPressed);
            if (menuButton != null) menuButton.onClick.RemoveListener(OnMenuPressed);
            ReleaseBlurTexture();
        }

        public void ShowDefeat()
        {
            Show(ScreenKind.Defeat, DefeatTitle, RestartLabel);
        }

        public void ShowVictory()
        {
            Show(ScreenKind.Victory, VictoryTitle, NextLabel);
        }

        public void HideImmediate()
        {
            if (showRoutine != null)
            {
                StopCoroutine(showRoutine);
                showRoutine = null;
            }

            currentKind = ScreenKind.None;

            if (screenGroup != null)
            {
                screenGroup.alpha = 0f;
                screenGroup.interactable = false;
                screenGroup.blocksRaycasts = false;
                screenGroup.gameObject.SetActive(false);
            }
        }

        private void Show(ScreenKind kind, string title, string primaryLabel)
        {
            if (currentKind != ScreenKind.None)
            {
                return;
            }

            currentKind = kind;

            if (titleText != null) titleText.text = title;
            if (primaryButtonLabel != null) primaryButtonLabel.text = primaryLabel;
            if (menuButtonLabel != null) menuButtonLabel.text = MenuLabel;

            showRoutine = StartCoroutine(ShowRoutine());
        }

        private IEnumerator ShowRoutine()
        {
            SetHudVisible(false);

            // Снимок экрана доступен только в конце кадра, после отрисовки.
            yield return new WaitForEndOfFrame();
            CaptureBlurredBackground();

            if (screenGroup != null)
            {
                screenGroup.gameObject.SetActive(true);
                screenGroup.alpha = 0f;
                screenGroup.interactable = false;
                screenGroup.blocksRaycasts = true;
            }

            SetButtonsInteractable(true);

            float elapsed = 0f;
            while (elapsed < FadeInDuration)
            {
                elapsed += Time.unscaledDeltaTime;
                if (screenGroup != null)
                {
                    screenGroup.alpha = Mathf.Clamp01(elapsed / FadeInDuration);
                }

                yield return null;
            }

            if (screenGroup != null)
            {
                screenGroup.alpha = 1f;
                screenGroup.interactable = true;
            }

            showRoutine = null;
        }

        private void CaptureBlurredBackground()
        {
            if (blurredBackground == null)
            {
                return;
            }

            Texture2D screenshot = ScreenCapture.CaptureScreenshotAsTexture();
            if (screenshot == null)
            {
                return;
            }

            int width = screenshot.width;
            int height = screenshot.height;
            int targetWidth = Mathf.Max(8, width / blurDownsample);
            int targetHeight = Mathf.Max(8, height / blurDownsample);

            // Прогрессивное уменьшение вдвое: каждый билинейный Blit усредняет 2×2 — это box-фильтр.
            RenderTexture current = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32);
            current.filterMode = FilterMode.Bilinear;
            Graphics.Blit(screenshot, current);
            Destroy(screenshot);

            while (current.width / 2 >= targetWidth && current.height / 2 >= targetHeight)
            {
                RenderTexture half = RenderTexture.GetTemporary(current.width / 2, current.height / 2, 0, RenderTextureFormat.ARGB32);
                half.filterMode = FilterMode.Bilinear;
                Graphics.Blit(current, half);
                RenderTexture.ReleaseTemporary(current);
                current = half;
            }

            // Дополнительные проходы «вниз-вверх» на малом разрешении для более мягкого размытия.
            for (int i = 0; i < extraBlurPasses; i++)
            {
                RenderTexture down = RenderTexture.GetTemporary(Mathf.Max(4, current.width / 2), Mathf.Max(4, current.height / 2), 0, RenderTextureFormat.ARGB32);
                down.filterMode = FilterMode.Bilinear;
                Graphics.Blit(current, down);

                RenderTexture up = RenderTexture.GetTemporary(current.width, current.height, 0, RenderTextureFormat.ARGB32);
                up.filterMode = FilterMode.Bilinear;
                Graphics.Blit(down, up);

                RenderTexture.ReleaseTemporary(down);
                RenderTexture.ReleaseTemporary(current);
                current = up;
            }

            ReleaseBlurTexture();
            blurTexture = new RenderTexture(current.width, current.height, 0, RenderTextureFormat.ARGB32)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                name = "EndScreenBlur"
            };
            blurTexture.Create();
            Graphics.Blit(current, blurTexture);
            RenderTexture.ReleaseTemporary(current);

            blurredBackground.texture = blurTexture;
            float brightness = 1f - backgroundDim;
            blurredBackground.color = new Color(brightness, brightness, brightness, 1f);
        }

        private void ReleaseBlurTexture()
        {
            if (blurTexture != null)
            {
                if (blurredBackground != null && blurredBackground.texture == blurTexture)
                {
                    blurredBackground.texture = null;
                }

                blurTexture.Release();
                Destroy(blurTexture);
                blurTexture = null;
            }
        }

        private void SetHudVisible(bool visible)
        {
            if (hideBeforeCapture == null)
            {
                return;
            }

            for (int i = 0; i < hideBeforeCapture.Length; i++)
            {
                if (hideBeforeCapture[i] != null)
                {
                    hideBeforeCapture[i].SetActive(visible);
                }
            }
        }

        private void SetButtonsInteractable(bool interactable)
        {
            if (primaryButton != null) primaryButton.interactable = interactable;
            if (menuButton != null) menuButton.interactable = interactable;
        }

        private void OnPrimaryPressed()
        {
            GameManager gm = GameManager.Instance;
            if (gm == null)
            {
                return;
            }

            SetButtonsInteractable(false);

            if (currentKind == ScreenKind.Victory)
            {
                gm.LoadNextLevel();
            }
            else
            {
                gm.RestartLevel();
            }
        }

        private void OnMenuPressed()
        {
            GameManager gm = GameManager.Instance;
            if (gm == null)
            {
                return;
            }

            SetButtonsInteractable(false);
            gm.ReturnToMainMenu();
        }
    }
}
