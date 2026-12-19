using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace AetherOutpost.Core
{
    /// <summary>
    /// Контроллер UI сцены MainMenu (Module 1.1 + 1.2).
    /// • Смена панелей анимирована: кнопки старой панели исчезают (UIButtonAppear, 1.0 с),
    ///   затем появляется новая панель, её кнопки появляются.
    /// • После прохождения последнего уровня («Далее» на экране победы) открывается тот же сюжетный фрейм
    ///   в режиме «Результат Расследования»: итоговый текст и только кнопка «В Меню».
    /// Кнопки сцены вызывают GameManager через этот класс, а не напрямую, потому что GameManager
    /// живёт в DontDestroyOnLoad: при повторной загрузке меню прямые ссылки OnClick на него ломаются.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MainMenuController : MonoBehaviour
    {
        [Header("Panels")]
        [SerializeField] private GameObject mainPanel;
        [SerializeField] private GameObject levelSelectPanel;
        [SerializeField] private GameObject settingsPanel;
        [SerializeField] private GameObject narrativePanel;
        [SerializeField] private GameObject loadingPanel;

        [Header("Main Panel Buttons")]
        [SerializeField] private Button startButton;
        [SerializeField] private Button levelSelectButton;
        [SerializeField] private Button settingsButton;
        [SerializeField] private Button exitButton;

        [Header("Кнопка «Начать» / «Продолжить»")]
        [Tooltip("Текст кнопки. Пусто — найдётся автоматически внутри Start Button.")]
        [SerializeField] private TMP_Text startButtonLabel;
        [SerializeField] private string startText = "Начать";
        [Tooltip("Первый уровень пройден: кнопка ведёт на самый дальний открытый уровень (2 или 3).")]
        [SerializeField] private string continueText = "Продолжить";
        [Tooltip("Игра пройдена: кнопка скрывается, остальные кнопки поднимаются (нужен Vertical Layout Group у их родителя).")]
        [SerializeField] private bool hideStartButtonWhenCompleted = true;

        [Header("Level Select Panel")]
        [Tooltip("Кнопки уровней по порядку: [0] = Уровень 1, [1] = Уровень 2, [2] = Уровень 3.")]
        [SerializeField] private Button[] levelButtons = new Button[3];
        [SerializeField] private Button levelSelectBackButton;

        [Header("Settings Panel")]
        [SerializeField] private Button settingsBackButton;

        [Header("Narrative UI Frame")]
        [SerializeField] private TMP_Text narrativeLevelLabel;
        [SerializeField] private TMP_Text narrativeBodyText;
        [SerializeField] private Button beginInvestigationButton;
        [Tooltip("Кнопка «В Меню» в сюжетном фрейме — видна только в режиме «Результат Расследования».")]
        [SerializeField] private Button narrativeMenuButton;

        [Header("Loading (необязательно)")]
        [Tooltip("Image с Image Type = Filled.")]
        [SerializeField] private Image loadingFillImage;
        [SerializeField] private TMP_Text loadingPercentText;

        private GameManager gameManager;
        private GameObject pendingPanel;
        private GameObject hidingPanel;
        private bool isTransitioning;

        private void Awake()
        {
            Bind(startButton, OnStartPressed);
            Bind(levelSelectButton, OnLevelSelectPressed);
            Bind(settingsButton, OnSettingsPressed);
            Bind(exitButton, OnExitPressed);
            Bind(levelSelectBackButton, ShowMainPanel);
            Bind(settingsBackButton, ShowMainPanel);
            Bind(beginInvestigationButton, OnBeginInvestigationPressed);
            Bind(narrativeMenuButton, OnNarrativeMenuPressed);

            for (int i = 0; i < levelButtons.Length; i++)
            {
                if (levelButtons[i] == null)
                {
                    continue;
                }

                int levelNumber = i + 1;
                levelButtons[i].onClick.AddListener(() => OnLevelButtonPressed(levelNumber));
            }
        }

        private IEnumerator Start()
        {
            gameManager = GameManager.Instance;

            if (gameManager == null)
            {
                Debug.LogError("[MainMenuController] GameManager не найден в сцене. Добавьте объект GameManager в MainMenu.", this);
                yield break;
            }

            gameManager.LoadingProgressChanged += OnLoadingProgressChanged;

            // Первый запуск игры: меню показывается только после загрузки его музыки (GameAudio).
            GameAudio audioCenter = GameAudio.Instance;
            if (audioCenter != null && !audioCenter.IsMenuAudioReady)
            {
                foreach (GameObject panel in Panels())
                {
                    UIVisibility.Hide(panel, true);
                }

                if (loadingPanel != null)
                {
                    loadingPanel.SetActive(true);
                }

                while (!audioCenter.IsMenuAudioReady)
                {
                    OnLoadingProgressChanged(audioCenter.MenuPreloadProgress);
                    yield return null;
                }

                OnLoadingProgressChanged(1f);
            }

            // Своя заставка при запуске: меню (и его музыка) появляется только после неё.
            if (IntroSplash.IsPlaying)
            {
                foreach (GameObject panel in Panels())
                {
                    UIVisibility.Hide(panel, true);
                }

                while (IntroSplash.IsPlaying)
                {
                    yield return null;
                }
            }

            // Первая раскладка сцены — без анимации исчезновения (кнопки нужной панели всё равно появятся).
            if (gameManager.ConsumePendingFinalResultRequest())
            {
                ShowFinalResultPanel(true);
            }
            else if (gameManager.ConsumePendingNarrativeRequest())
            {
                ShowNarrativePanel(true);
            }
            else
            {
                ShowMainPanel(true);
            }
        }

        private void OnDestroy()
        {
            Unbind(startButton, OnStartPressed);
            Unbind(levelSelectButton, OnLevelSelectPressed);
            Unbind(settingsButton, OnSettingsPressed);
            Unbind(exitButton, OnExitPressed);
            Unbind(levelSelectBackButton, ShowMainPanel);
            Unbind(settingsBackButton, ShowMainPanel);
            Unbind(beginInvestigationButton, OnBeginInvestigationPressed);
            Unbind(narrativeMenuButton, OnNarrativeMenuPressed);

            for (int i = 0; i < levelButtons.Length; i++)
            {
                if (levelButtons[i] != null)
                {
                    levelButtons[i].onClick.RemoveAllListeners();
                }
            }

            if (gameManager != null)
            {
                gameManager.LoadingProgressChanged -= OnLoadingProgressChanged;
            }
        }

        #region Button Handlers

        private void OnStartPressed()
        {
            if (gameManager == null)
            {
                return;
            }

            // «Начать» — Уровень 1; «Продолжить» — самый дальний открытый уровень.
            int levelNumber = gameManager.HasProgress ? gameManager.ContinueLevelNumber : 1;
            if (gameManager.SelectLevel(levelNumber))
            {
                ShowNarrativePanel();
            }
        }

        /// <summary>
        /// Подпись и видимость кнопки «Начать/Продолжить» по сохранённому прогрессу.
        /// Вызывается до показа главной панели — кнопка появляется уже в нужном виде.
        /// </summary>
        private void RefreshStartButton()
        {
            if (startButton == null || gameManager == null)
            {
                return;
            }

            bool visible = !(hideStartButtonWhenCompleted && gameManager.IsGameCompleted);
            if (startButton.gameObject.activeSelf != visible)
            {
                startButton.gameObject.SetActive(visible);
            }

            if (startButtonLabel == null)
            {
                startButtonLabel = startButton.GetComponentInChildren<TMP_Text>(true);
            }

            if (startButtonLabel != null)
            {
                startButtonLabel.text = gameManager.HasProgress ? continueText : startText;
            }
        }

        private void OnLevelSelectPressed()
        {
            if (gameManager == null || !gameManager.CanOpenLevelSelection)
            {
                return;
            }

            RefreshLevelButtons();
            ShowOnly(levelSelectPanel);
        }

        private void OnLevelButtonPressed(int levelNumber)
        {
            if (gameManager != null && gameManager.SelectLevel(levelNumber))
            {
                ShowNarrativePanel();
            }
        }

        private void OnSettingsPressed()
        {
            ShowOnly(settingsPanel);
        }

        private void OnExitPressed()
        {
            if (gameManager != null)
            {
                gameManager.QuitGame();
            }
        }

        private void OnNarrativeMenuPressed()
        {
            ShowMainPanel();
        }

        private void OnBeginInvestigationPressed()
        {
            if (gameManager == null || gameManager.IsLoadingScene)
            {
                return;
            }

            if (beginInvestigationButton != null)
            {
                beginInvestigationButton.interactable = false;
            }

            OnLoadingProgressChanged(0f);
            if (loadingPanel != null)
            {
                loadingPanel.SetActive(true);
            }

            gameManager.BeginInvestigation();
        }

        #endregion

        #region Panels

        private void ShowMainPanel()
        {
            ShowMainPanel(false);
        }

        private void ShowMainPanel(bool instant)
        {
            if (gameManager != null)
            {
                gameManager.EnterMainMenuState();
            }

            if (levelSelectButton != null && gameManager != null)
            {
                levelSelectButton.interactable = gameManager.CanOpenLevelSelection;
            }

            RefreshStartButton();

            ShowOnly(mainPanel, instant);
        }

        private void ShowNarrativePanel(bool instant = false)
        {
            LevelDefinition level = gameManager != null ? gameManager.CurrentLevel : null;

            SetNarrativeTexts(
                level != null ? $"Уровень {level.LevelNumber}" : string.Empty,
                level != null ? level.NarrativeText : string.Empty);

            SetNarrativeMode(finalResult: false);
            ShowOnly(narrativePanel, instant);
        }

        /// <summary>
        /// Итог после последнего уровня: заголовок «Результат Расследования», итоговый текст, только «В Меню».
        /// </summary>
        private void ShowFinalResultPanel(bool instant = false)
        {
            SetNarrativeTexts(
                gameManager != null ? gameManager.FinalResultTitle : "Результат Расследования",
                gameManager != null ? gameManager.FinalResultText : string.Empty);

            SetNarrativeMode(finalResult: true);
            ShowOnly(narrativePanel, instant);
        }

        private void SetNarrativeTexts(string title, string body)
        {
            if (narrativeLevelLabel != null)
            {
                narrativeLevelLabel.text = title;
            }

            if (narrativeBodyText != null)
            {
                narrativeBodyText.text = body;
            }
        }

        /// <summary>
        /// Обычный фрейм: «Приступить к расследованию». Итоговый: только «В Меню».
        /// Вызывается до показа панели — кнопки появятся с анимацией вместе с панелью.
        /// </summary>
        private void SetNarrativeMode(bool finalResult)
        {
            bool panelVisible = narrativePanel != null && narrativePanel.activeInHierarchy;

            if (beginInvestigationButton != null)
            {
                beginInvestigationButton.interactable = !finalResult;
                SetButtonVisible(beginInvestigationButton, !finalResult, panelVisible);
            }

            if (narrativeMenuButton != null)
            {
                narrativeMenuButton.interactable = finalResult;
                SetButtonVisible(narrativeMenuButton, finalResult, panelVisible);
            }
            else if (finalResult)
            {
                Debug.LogWarning("[MainMenuController] Не назначена кнопка «В Меню» сюжетного фрейма (Narrative Menu Button).", this);
            }
        }

        private static void SetButtonVisible(Button button, bool visible, bool animate)
        {
            if (animate)
            {
                UIVisibility.SetVisible(button.gameObject, visible);
            }
            else
            {
                button.gameObject.SetActive(visible);
            }
        }

        /// <summary>
        /// Показ панели с анимацией: сначала исчезают кнопки текущей панели, затем она выключается
        /// и включается новая (её кнопки появляются). Повторные нажатия во время перехода
        /// запоминаются — будет показана последняя запрошенная панель.
        /// </summary>
        private void ShowOnly(GameObject panelToShow, bool instant = false)
        {
            if (loadingPanel != null && loadingPanel != panelToShow)
            {
                loadingPanel.SetActive(false);
            }

            pendingPanel = panelToShow;

            if (instant)
            {
                isTransitioning = false;
                hidingPanel = null;

                foreach (GameObject panel in Panels())
                {
                    if (panel != panelToShow)
                    {
                        UIVisibility.Hide(panel, true);
                    }
                }

                UIVisibility.Show(panelToShow);
                return;
            }

            if (isTransitioning)
            {
                // Вернулись к панели, которая как раз исчезает, — разворачиваем её обратно.
                if (panelToShow == hidingPanel)
                {
                    isTransitioning = false;
                    hidingPanel = null;
                    UIVisibility.Show(panelToShow);
                }

                return;
            }

            ContinueTransition();
        }

        private void ContinueTransition()
        {
            GameObject target = pendingPanel;
            GameObject visible = null;

            foreach (GameObject panel in Panels())
            {
                if (panel == null || panel == target || !panel.activeSelf)
                {
                    continue;
                }

                if (visible == null)
                {
                    visible = panel;
                }
                else
                {
                    UIVisibility.Hide(panel, true);
                }
            }

            if (visible == null)
            {
                isTransitioning = false;
                hidingPanel = null;
                UIVisibility.Show(target);
                return;
            }

            isTransitioning = true;
            hidingPanel = visible;

            UIVisibility.Hide(visible, false, () =>
            {
                if (hidingPanel != visible)
                {
                    return;
                }

                isTransitioning = false;
                hidingPanel = null;
                ContinueTransition();
            });
        }

        private IEnumerable<GameObject> Panels()
        {
            yield return mainPanel;
            yield return levelSelectPanel;
            yield return settingsPanel;
            yield return narrativePanel;
        }

        private void RefreshLevelButtons()
        {
            for (int i = 0; i < levelButtons.Length; i++)
            {
                if (levelButtons[i] == null)
                {
                    continue;
                }

                int levelNumber = i + 1;
                bool exists = levelNumber <= gameManager.LevelCount;
                levelButtons[i].gameObject.SetActive(exists);
                levelButtons[i].interactable = exists && gameManager.IsLevelUnlocked(levelNumber);
            }
        }

        #endregion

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

        private void OnLoadingProgressChanged(float progress)
        {
            if (loadingFillImage != null)
            {
                loadingFillImage.fillAmount = progress;
            }

            if (loadingPercentText != null)
            {
                loadingPercentText.text = $"{Mathf.RoundToInt(progress * 100f)}%";
            }
        }
    }
}
