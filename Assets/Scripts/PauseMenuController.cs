using System.Collections;
using AetherOutpost.Core;
using UnityEngine;
using UnityEngine.UI;

namespace AetherOutpost.Gameplay
{
    /// <summary>
    /// Кнопка Menu/Pause (Module 2.1, верхний правый угол) и оверлей паузы с затемнением фона.
    /// Сама пауза (Time.timeScale = 0 и понижение pitch в AudioMixer) выполняется в GameManager.
    /// Кнопки: «Продолжить», «Начать Заново», «В Меню».
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PauseMenuController : MonoBehaviour
    {
        [Header("Top-Right Button")]
        [SerializeField] private Button pauseButton;

        [Header("Pause Overlay")]
        [Tooltip("Корень оверлея: Image затемнения на весь экран + CanvasGroup.")]
        [SerializeField] private CanvasGroup pauseOverlay;
        [SerializeField] private Button resumeButton;
        [SerializeField] private Button restartButton;
        [SerializeField] private Button mainMenuButton;
        [SerializeField, Min(0f)] private float fadeDuration = 0.25f;

        private GameManager gameManager;
        private Coroutine fadeRoutine;

        private void Awake()
        {
            Bind(pauseButton, OnPausePressed);
            Bind(resumeButton, OnResumePressed);
            Bind(restartButton, OnRestartPressed);
            Bind(mainMenuButton, OnMainMenuPressed);

            SetOverlayImmediate(false);
        }

        private void Start()
        {
            gameManager = GameManager.Instance;
            if (gameManager == null)
            {
                Debug.LogError("[PauseMenuController] GameManager не найден. Добавьте префаб GameManager в сцену.", this);
                return;
            }

            gameManager.PauseChanged += OnPauseChanged;
            gameManager.StateChanged += OnStateChanged;
            RefreshPauseButton(gameManager.CurrentState);
        }

        private void OnDestroy()
        {
            Unbind(pauseButton, OnPausePressed);
            Unbind(resumeButton, OnResumePressed);
            Unbind(restartButton, OnRestartPressed);
            Unbind(mainMenuButton, OnMainMenuPressed);

            if (gameManager != null)
            {
                gameManager.PauseChanged -= OnPauseChanged;
                gameManager.StateChanged -= OnStateChanged;
            }
        }

        private void OnPausePressed()
        {
            if (gameManager != null)
            {
                gameManager.TogglePause();
            }
        }

        private void OnResumePressed()
        {
            if (gameManager != null)
            {
                gameManager.ResumeGame();
            }
        }

        private void OnRestartPressed()
        {
            if (gameManager != null)
            {
                SetButtonsInteractable(false);
                gameManager.RestartLevel();
            }
        }

        private void OnMainMenuPressed()
        {
            if (gameManager != null)
            {
                SetButtonsInteractable(false);
                gameManager.ReturnToMainMenu();
            }
        }

        private void OnPauseChanged(bool paused)
        {
            if (paused)
            {
                SetButtonsInteractable(true);
            }

            if (fadeRoutine != null)
            {
                StopCoroutine(fadeRoutine);
            }

            fadeRoutine = StartCoroutine(FadeOverlay(paused));
        }

        private void OnStateChanged(GameState previous, GameState current)
        {
            RefreshPauseButton(current);
        }

        private void RefreshPauseButton(GameState state)
        {
            if (pauseButton == null)
            {
                return;
            }

            // Loading тоже считается «доступным», чтобы кнопка не мигала исчезновением/появлением при входе в сцену.
            bool available = state == GameState.ARPlacement
                             || state == GameState.DeviceInitialization
                             || state == GameState.Playing
                             || state == GameState.Paused
                             || state == GameState.Loading;

            // Появление/исчезновение с анимацией кнопки (UIButtonAppear).
            UIVisibility.SetVisible(pauseButton.gameObject, available);
        }

        private IEnumerator FadeOverlay(bool show)
        {
            if (pauseOverlay == null)
            {
                yield break;
            }

            pauseOverlay.interactable = show;
            pauseOverlay.blocksRaycasts = show;

            float duration;
            if (show)
            {
                // Кнопки «Продолжить / Начать Заново / В Меню» появляются сами (OnEnable → UIButtonAppear).
                UIVisibility.Show(pauseOverlay.gameObject);
                duration = fadeDuration;
            }
            else
            {
                // Кнопки исчезают 1.0 с; затемнение гаснет синхронно, иначе анимацию кнопок не будет видно.
                // Объект выключит UIVisibility после окончания анимации кнопок.
                UIVisibility.Hide(pauseOverlay.gameObject);
                duration = Mathf.Max(fadeDuration, UIButtonAppear.DefaultDuration);
            }

            float start = pauseOverlay.alpha;
            float target = show ? 1f : 0f;

            if (duration > 0f)
            {
                float elapsed = 0f;
                while (elapsed < duration)
                {
                    // Time.timeScale == 0 на паузе, поэтому используется unscaledDeltaTime.
                    elapsed += Time.unscaledDeltaTime;
                    pauseOverlay.alpha = Mathf.Lerp(start, target, Mathf.Clamp01(elapsed / duration));
                    yield return null;
                }
            }

            pauseOverlay.alpha = target;

            if (!show && pauseOverlay.gameObject.activeSelf && pauseOverlay.GetComponentInChildren<UIButtonAppear>() == null)
            {
                pauseOverlay.gameObject.SetActive(false);
            }

            fadeRoutine = null;
        }

        private void SetOverlayImmediate(bool show)
        {
            if (pauseOverlay == null)
            {
                return;
            }

            pauseOverlay.alpha = show ? 1f : 0f;
            pauseOverlay.interactable = show;
            pauseOverlay.blocksRaycasts = show;
            pauseOverlay.gameObject.SetActive(show);
        }

        private void SetButtonsInteractable(bool interactable)
        {
            if (resumeButton != null) resumeButton.interactable = interactable;
            if (restartButton != null) restartButton.interactable = interactable;
            if (mainMenuButton != null) mainMenuButton.interactable = interactable;
        }

        private static void Bind(Button button, UnityEngine.Events.UnityAction action)
        {
            if (button != null)
            {
                button.onClick.AddListener(action);
            }
        }

        private static void Unbind(Button button, UnityEngine.Events.UnityAction action)
        {
            if (button != null)
            {
                button.onClick.RemoveListener(action);
            }
        }
    }
}
