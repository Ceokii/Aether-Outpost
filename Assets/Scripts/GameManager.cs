using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.SceneManagement;

namespace AetherOutpost.Core
{
    /// <summary>
    /// Глобальные состояния игры.
    /// </summary>
    public enum GameState
    {
        Boot = 0,
        MainMenu = 1,
        Narrative = 2,
        Loading = 3,
        ARPlacement = 4,
        DeviceInitialization = 5,
        Playing = 6,
        Paused = 7,
        Victory = 8,
        Defeat = 9
    }

    /// <summary>
    /// Центральный менеджер игры (Singleton, живёт между сценами).
    /// Отвечает за: состояния игры, выбор уровня и прогрессию, асинхронную загрузку сцен,
    /// паузу (Time.timeScale + понижение pitch в AudioMixer) и замедление музыки при победе.
    /// </summary>
    [DefaultExecutionOrder(-1000)]
    [DisallowMultipleComponent]
    public sealed class GameManager : MonoBehaviour
    {
        private const string HighestUnlockedLevelKey = "AetherOutpost.HighestUnlockedLevel";
        private const string GameCompletedKey = "AetherOutpost.GameCompleted";
        private const float NormalPitch = 1f;

        public static GameManager Instance { get; private set; }

        [Header("Scenes (должны быть добавлены в Build Profiles → Scene List)")]
        [SerializeField] private string mainMenuSceneName = "MainMenu";
        [SerializeField] private string arGameplaySceneName = "ARGameplay";

        [Header("Levels (Module 6.1)")]
        [Tooltip("При запуске принудительно загрузить матрицу уровней строго по ТЗ (L1: 7/10–15/100N, " +
                 "L2: 11/8–12/60N-40T, L3: 19/6–9/40N-30T-30S; первый спавн L2/L3 — Normal). " +
                 "Выключите, только если осознанно правите уровни в инспекторе.")]
        [SerializeField] private bool enforceSpecLevelMatrix = true;
        [SerializeField] private LevelDefinition[] levels = LevelDefinition.CreateDefaultMatrix();

        [Header("Тексты перед уровнями (редактируйте здесь)")]
        [Tooltip("[0] — текст перед Уровнем 1, [1] — перед Уровнем 2, [2] — перед Уровнем 3. " +
                 "Пустая строка — текст по умолчанию. Действует и при включённом Enforce Spec Level Matrix.")]
        [SerializeField, TextArea(3, 12)] private string[] levelNarrativeTexts = CreateDefaultNarrativeTexts();

        [Header("Final Result (после последнего уровня)")]
        [SerializeField] private string finalResultTitle = "Результат Расследования";
        [SerializeField, TextArea(4, 12)] private string finalResultText =
            "Девятнадцать снимков легли на стол. На каждом — одно и то же: силуэты, которых не видит глаз, " +
            "но видит вспышка. Девайс не просто привлекал их — он открывал им дорогу.\n\n" +
            "Источник аномалии найден и отключён. Эфирные колебания в квартале затихли. " +
            "Расследование закрыто, но архив снимков остаётся открытым: " +
            "где-то сигнал всё ещё ждёт, когда его снова услышат.";

        [Header("Audio Mixer")]
        [SerializeField] private AudioMixer audioMixer;
        [Tooltip("Exposed-параметр Pitch группы Master. Понижается на паузе.")]
        [SerializeField] private string masterPitchParameter = "MasterPitch";
        [Tooltip("Exposed-параметр Pitch группы Music. Понижается при победе.")]
        [SerializeField] private string musicPitchParameter = "MusicPitch";
        [Tooltip("Exposed-параметр Pitch группы SFX. Понижается, когда поле Девайса красное.")]
        [SerializeField] private string sfxPitchParameter = "SFXPitch";

        [Header("Danger Slowdown (поле красное)")]
        [Tooltip("Музыка и SFX замедляются на 33% → pitch 0.67.")]
        [SerializeField, Range(0.1f, 1f)] private float dangerPitch = 0.67f;
        [SerializeField, Min(0f)] private float dangerPitchTransitionDuration = 0.6f;

        [Header("Pause")]
        [SerializeField, Range(0.1f, 1f)] private float pausedMasterPitch = 0.5f;
        [SerializeField, Min(0f)] private float pausePitchTransitionDuration = 0.3f;
        [Tooltip("Автоматически ставить паузу, когда приложение уходит в фон во время AR-игры.")]
        [SerializeField] private bool pauseWhenApplicationLosesFocus = true;

        [Header("Victory")]
        [SerializeField, Range(0.1f, 1f)] private float victoryMusicPitch = 0.6f;
        [SerializeField, Min(0f)] private float victoryPitchTransitionDuration = 0.5f;

        [Header("Debug")]
        [SerializeField] private bool logStateChanges = true;

        private GameState currentState = GameState.Boot;
        private GameState stateBeforePause = GameState.Boot;
        private int currentLevelIndex;
        private int highestUnlockedLevel = 1;
        private bool isGameCompleted;
        private bool isLoadingScene;
        private bool openNarrativeOnMenuLoad;
        private bool openFinalResultOnMenuLoad;
        private Coroutine masterPitchRoutine;
        private Coroutine musicPitchRoutine;
        private Coroutine sfxPitchRoutine;
        private float currentSfxPitch = NormalPitch;
        private bool isDangerSlowdownActive;
        private float currentMasterPitch = NormalPitch;
        private float currentMusicPitch = NormalPitch;
        private readonly HashSet<string> missingMixerParameters = new HashSet<string>();

        /// <summary>Вызывается при смене состояния: (предыдущее, новое).</summary>
        public event Action<GameState, GameState> StateChanged;

        /// <summary>Вызывается при постановке/снятии паузы.</summary>
        public event Action<bool> PauseChanged;

        /// <summary>Вызывается при выборе уровня.</summary>
        public event Action<LevelDefinition> LevelSelected;

        /// <summary>
        /// Начинается смена сцены (имя новой сцены). Вызывается, пока текущая сцена ещё жива —
        /// AR-сцена успевает корректно остановить сессию и удалить якоря до выгрузки.
        /// </summary>
        public event Action<string> SceneLoadStarting;

        /// <summary>Прогресс асинхронной загрузки сцены 0..1.</summary>
        public event Action<float> LoadingProgressChanged;

        public GameState CurrentState => currentState;
        public bool IsPaused => currentState == GameState.Paused;
        public bool IsLoadingScene => isLoadingScene;
        public int LevelCount => levels != null ? levels.Length : 0;
        public int CurrentLevelNumber => currentLevelIndex + 1;
        public LevelDefinition CurrentLevel => GetLevel(CurrentLevelNumber);
        public int HighestUnlockedLevel => highestUnlockedLevel;
        public bool CanOpenLevelSelection => highestUnlockedLevel > 1;

        /// <summary>Последний уровень пройден хотя бы раз (кнопка «Начать/Продолжить» в меню скрывается).</summary>
        public bool IsGameCompleted => isGameCompleted;

        /// <summary>Пройден ли первый уровень (кнопка называется «Продолжить»).</summary>
        public bool HasProgress => highestUnlockedLevel > 1;

        /// <summary>Уровень для кнопки «Начать/Продолжить»: самый дальний открытый (1, 2 или 3).</summary>
        public int ContinueLevelNumber => Mathf.Clamp(highestUnlockedLevel, 1, Mathf.Max(1, LevelCount));
        public bool HasNextLevel => CurrentLevelNumber < LevelCount;
        public AudioMixer AudioMixer => audioMixer;
        public string FinalResultTitle => finalResultTitle;
        public string FinalResultText => finalResultText;

        /// <summary>В меню сейчас показан итоговый фрейм «Результат Расследования».</summary>
        public bool IsFinalResultActive { get; private set; }
        public bool IsDangerSlowdownActive => isDangerSlowdownActive;
        public float DangerPitch => dangerPitch;

        /// <summary>Текущий pitch группы Music (1 — норма; 0.67 — красное поле; 0.6 — победа).</summary>
        public float CurrentMusicPitch => currentMusicPitch;

        /// <summary>Текущий pitch группы Master (понижается на паузе).</summary>
        public float CurrentMasterPitch => currentMasterPitch;
        public string MainMenuSceneName => mainMenuSceneName;
        public string ArGameplaySceneName => arGameplaySceneName;

        /// <summary>
        /// Визит в меню после прохождения последнего уровня (показан «Результат Расследования»).
        /// Пока true, в меню вместо темы №1 играет тема №3. Сбрасывается при запуске любого уровня.
        /// </summary>
        public bool IsPostFinalMenuSession { get; private set; }

        #region Unity Lifecycle

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;

            if (transform.parent != null)
            {
                transform.SetParent(null);
            }

            DontDestroyOnLoad(gameObject);

            if (enforceSpecLevelMatrix || levels == null || levels.Length == 0)
            {
                levels = LevelDefinition.CreateDefaultMatrix();
            }

            ApplyNarrativeTexts();

            ValidateLevelsAtRuntime();

            LoadProgress();
            Time.timeScale = 1f;
        }

        private void Start()
        {
            // AudioMixer.SetFloat игнорируется в Awake, поэтому громкость и pitch применяются в Start.
            SettingsManager.ApplySavedVolumes(audioMixer);
            SetMixerPitchImmediate(masterPitchParameter, NormalPitch, ref currentMasterPitch);
            SetMixerPitchImmediate(musicPitchParameter, NormalPitch, ref currentMusicPitch);
            SetMixerPitchImmediate(sfxPitchParameter, NormalPitch, ref currentSfxPitch);

            GameState initialState = SceneManager.GetActiveScene().name == arGameplaySceneName
                ? GameState.ARPlacement
                : GameState.MainMenu;

            SetState(initialState);
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
                Time.timeScale = 1f;
            }
        }

        private void OnApplicationPause(bool pauseStatus)
        {
            if (pauseStatus && pauseWhenApplicationLosesFocus && IsPausableState(currentState))
            {
                PauseGame();
            }
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            if (!hasFocus && pauseWhenApplicationLosesFocus && IsPausableState(currentState))
            {
                PauseGame();
            }
        }

        private void OnValidate()
        {
            if (levels == null)
            {
                return;
            }

            for (int i = 0; i < levels.Length; i++)
            {
                if (levels[i] != null && !levels[i].Validate(out string error))
                {
                    Debug.LogWarning($"[GameManager] {error}", this);
                }
            }
        }

        #endregion

        #region State Machine

        /// <summary>
        /// Переключает глобальное состояние игры. Используется AR-менеджерами следующих модулей
        /// (ARPlacement → DeviceInitialization → Playing → Victory/Defeat).
        /// </summary>
        public void SetState(GameState newState)
        {
            if (newState == currentState)
            {
                return;
            }

            GameState previousState = currentState;
            currentState = newState;

            if (logStateChanges)
            {
                Debug.Log($"[GameManager] State: {previousState} → {newState} (Level {CurrentLevelNumber})", this);
            }

            StateChanged?.Invoke(previousState, newState);
        }

        private static bool IsPausableState(GameState state)
        {
            return state == GameState.ARPlacement
                   || state == GameState.DeviceInitialization
                   || state == GameState.Playing;
        }

        #endregion

        #region Level Selection & Progression

        public LevelDefinition GetLevel(int levelNumber)
        {
            if (levels == null || levelNumber < 1 || levelNumber > levels.Length)
            {
                return null;
            }

            return levels[levelNumber - 1];
        }

        public bool IsLevelUnlocked(int levelNumber)
        {
            return levelNumber >= 1 && levelNumber <= LevelCount && levelNumber <= highestUnlockedLevel;
        }

        /// <summary>
        /// Кнопка «Начать»: всегда стартует уровень 1 через Narrative UI Frame.
        /// </summary>
        public void StartNewGame()
        {
            SelectLevel(1);
        }

        /// <summary>
        /// Выбор уровня (из «Начать», «Выбор уровня» или «Далее»). Переводит игру в состояние Narrative.
        /// </summary>
        public bool SelectLevel(int levelNumber)
        {
            if (isLoadingScene)
            {
                return false;
            }

            if (!IsLevelUnlocked(levelNumber))
            {
                Debug.LogWarning($"[GameManager] Уровень {levelNumber} закрыт или не существует.", this);
                return false;
            }

            currentLevelIndex = levelNumber - 1;
            IsFinalResultActive = false;
            LevelSelected?.Invoke(CurrentLevel);
            SetState(GameState.Narrative);
            return true;
        }

        /// <summary>
        /// Кнопка «Приступить к расследованию»: асинхронно загружает AR-сцену.
        /// </summary>
        public void BeginInvestigation()
        {
            if (currentState != GameState.Narrative && currentState != GameState.MainMenu)
            {
                Debug.LogWarning("[GameManager] BeginInvestigation вызывается только из Narrative UI Frame.", this);
                return;
            }

            if (IsFinalResultActive)
            {
                Debug.LogWarning("[GameManager] Итоговый фрейм не запускает уровень.", this);
                return;
            }

            LoadScene(arGameplaySceneName, GameState.ARPlacement);
        }

        /// <summary>
        /// Вызывается победным модулем (Module 6.2), когда Photos Taken == n.
        /// Открывает следующий уровень и замедляет музыку через AudioMixer.
        /// </summary>
        public void CompleteCurrentLevel()
        {
            if (currentState == GameState.Victory)
            {
                return;
            }

            if (currentState == GameState.Paused)
            {
                ResumeGame();
            }

            int nextLevel = CurrentLevelNumber + 1;
            if (nextLevel <= LevelCount && nextLevel > highestUnlockedLevel)
            {
                highestUnlockedLevel = nextLevel;
                SaveProgress();
            }

            if (CurrentLevelNumber >= LevelCount && !isGameCompleted)
            {
                isGameCompleted = true;
                SaveProgress();
            }

            SetState(GameState.Victory);
            TransitionMixerPitch(ref musicPitchRoutine, musicPitchParameter, victoryMusicPitch,
                victoryPitchTransitionDuration, PitchChannel.Music);
        }

        /// <summary>
        /// Вызывается модулем здоровья Девайса (Module 3.4) при фатальной третьей атаке.
        /// </summary>
        public void ReportDefeat()
        {
            if (currentState == GameState.Defeat)
            {
                return;
            }

            if (currentState == GameState.Paused)
            {
                ResumeGame();
            }

            SetState(GameState.Defeat);
        }

        /// <summary>
        /// Кнопка «Далее» на экране победы: открывает Narrative UI Frame следующего уровня.
        /// Если уровней больше нет — возврат в Главное Меню.
        /// </summary>
        public void LoadNextLevel()
        {
            if (HasNextLevel)
            {
                currentLevelIndex++;
                openNarrativeOnMenuLoad = true;
                openFinalResultOnMenuLoad = false;
            }
            else
            {
                // Последний уровень пройден — в меню открывается итоговый фрейм «Результат Расследования».
                openNarrativeOnMenuLoad = false;
                openFinalResultOnMenuLoad = true;
            }

            LoadScene(mainMenuSceneName, GameState.MainMenu);
        }

        /// <summary>
        /// Кнопка «Начать Заново»: перезапуск текущего уровня (AR-сцена загружается заново).
        /// </summary>
        public void RestartLevel()
        {
            openNarrativeOnMenuLoad = false;
            openFinalResultOnMenuLoad = false;
            LoadScene(arGameplaySceneName, GameState.ARPlacement);
        }

        /// <summary>
        /// Кнопка «В Меню».
        /// </summary>
        public void ReturnToMainMenu()
        {
            openNarrativeOnMenuLoad = false;
            openFinalResultOnMenuLoad = false;
            LoadScene(mainMenuSceneName, GameState.MainMenu);
        }

        /// <summary>
        /// Главное меню вызывает это при старте: если true — сразу показать Narrative UI Frame текущего уровня.
        /// Флаг сбрасывается после чтения.
        /// </summary>
        public bool ConsumePendingNarrativeRequest()
        {
            bool pending = openNarrativeOnMenuLoad;
            openNarrativeOnMenuLoad = false;

            if (pending)
            {
                LevelSelected?.Invoke(CurrentLevel);
                SetState(GameState.Narrative);
            }

            return pending;
        }

        /// <summary>
        /// Главное меню вызывает это при старте: если true — показать итоговый фрейм «Результат Расследования».
        /// Флаг сбрасывается после чтения.
        /// </summary>
        public bool ConsumePendingFinalResultRequest()
        {
            bool pending = openFinalResultOnMenuLoad;
            openFinalResultOnMenuLoad = false;

            if (pending)
            {
                IsFinalResultActive = true;
                IsPostFinalMenuSession = true;
                SetState(GameState.Narrative);
            }

            return pending;
        }

        /// <summary>
        /// Возврат из Narrative/выбора уровня в корень меню без загрузки сцены.
        /// </summary>
        public void EnterMainMenuState()
        {
            IsFinalResultActive = false;

            if (currentState == GameState.Narrative || currentState == GameState.Boot)
            {
                SetState(GameState.MainMenu);
            }
        }

        /// <summary>
        /// Кнопка «Выход».
        /// </summary>
        public void QuitGame()
        {
            SaveProgress();
            PlayerPrefs.Save();

#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        [ContextMenu("Reset Progress")]
        public void ResetProgress()
        {
            highestUnlockedLevel = 1;
            isGameCompleted = false;
            currentLevelIndex = 0;
            PlayerPrefs.DeleteKey(HighestUnlockedLevelKey);
            PlayerPrefs.DeleteKey(GameCompletedKey);
            PlayerPrefs.Save();
            Debug.Log("[GameManager] Прогресс сброшен.", this);
        }

        [ContextMenu("Unlock All Levels")]
        public void UnlockAllLevels()
        {
            highestUnlockedLevel = Mathf.Max(1, LevelCount);
            SaveProgress();
            Debug.Log("[GameManager] Все уровни открыты.", this);
        }

        [ContextMenu("Reset Levels To Spec")]
        public void ResetLevelsToSpec()
        {
            levels = LevelDefinition.CreateDefaultMatrix();
            ApplyNarrativeTexts();
            Debug.Log("[GameManager] Матрица уровней восстановлена строго по ТЗ.", this);
        }

        private static string[] CreateDefaultNarrativeTexts()
        {
            LevelDefinition[] defaults = LevelDefinition.CreateDefaultMatrix();
            var texts = new string[defaults.Length];
            for (int i = 0; i < defaults.Length; i++)
            {
                texts[i] = defaults[i].NarrativeText;
            }

            return texts;
        }

        /// <summary>Подставляет тексты из инспектора (поле «Тексты перед уровнями») в уровни.</summary>
        private void ApplyNarrativeTexts()
        {
            if (levels == null || levelNarrativeTexts == null)
            {
                return;
            }

            int count = Mathf.Min(levels.Length, levelNarrativeTexts.Length);
            for (int i = 0; i < count; i++)
            {
                if (levels[i] != null && !string.IsNullOrWhiteSpace(levelNarrativeTexts[i]))
                {
                    levels[i].SetNarrativeText(levelNarrativeTexts[i]);
                }
            }
        }

        private void ValidateLevelsAtRuntime()
        {
            for (int i = 0; i < levels.Length; i++)
            {
                LevelDefinition level = levels[i];
                if (level == null)
                {
                    Debug.LogError($"[GameManager] Уровень с индексом {i} пустой.", this);
                    continue;
                }

                if (!level.Validate(out string error))
                {
                    Debug.LogError($"[GameManager] {error}", this);
                }

                if (logStateChanges)
                {
                    Debug.Log($"[GameManager] Уровень {level.LevelNumber}: n = {level.TargetPhotos}, " +
                              $"спавн {level.MinSpawnInterval}–{level.MaxSpawnInterval} с, " +
                              $"N/T/S = {level.NormalChancePercent}/{level.ToughChancePercent}/{level.SpiralChancePercent}%, " +
                              $"первый Normal = {level.ForceFirstSpawnNormal}, " +
                              $"батарейки {level.BatteryMinSpawnInterval}–{level.BatteryMaxSpawnInterval} с.", this);
                }
            }
        }

        private void LoadProgress()
        {
            int saved = PlayerPrefs.GetInt(HighestUnlockedLevelKey, 1);
            highestUnlockedLevel = Mathf.Clamp(saved, 1, Mathf.Max(1, LevelCount));
            isGameCompleted = PlayerPrefs.GetInt(GameCompletedKey, 0) == 1;
        }

        private void SaveProgress()
        {
            PlayerPrefs.SetInt(HighestUnlockedLevelKey, highestUnlockedLevel);
            PlayerPrefs.SetInt(GameCompletedKey, isGameCompleted ? 1 : 0);
            PlayerPrefs.Save();
        }

        #endregion

        #region Pause

        /// <summary>
        /// Кнопка Menu/Pause в AR-сцене (Module 2.1).
        /// </summary>
        public void TogglePause()
        {
            if (IsPaused)
            {
                ResumeGame();
            }
            else
            {
                PauseGame();
            }
        }

        /// <summary>
        /// Time.timeScale = 0 + понижение pitch Master-группы AudioMixer.
        /// </summary>
        public void PauseGame()
        {
            if (IsPaused || isLoadingScene || !IsPausableState(currentState))
            {
                return;
            }

            stateBeforePause = currentState;
            Time.timeScale = 0f;
            SetState(GameState.Paused);

            TransitionMixerPitch(ref masterPitchRoutine, masterPitchParameter, pausedMasterPitch,
                pausePitchTransitionDuration, PitchChannel.Master);

            PauseChanged?.Invoke(true);
        }

        /// <summary>
        /// Кнопка «Продолжить».
        /// </summary>
        public void ResumeGame()
        {
            if (!IsPaused)
            {
                return;
            }

            Time.timeScale = 1f;
            SetState(stateBeforePause);

            TransitionMixerPitch(ref masterPitchRoutine, masterPitchParameter, NormalPitch,
                pausePitchTransitionDuration, PitchChannel.Master);

            PauseChanged?.Invoke(false);
        }

        #endregion

        #region Danger Slowdown

        /// <summary>
        /// Поле Девайса красное: музыка и SFX замедляются на 33% (pitch групп Music и SFX = 0.67).
        /// false — вернуть нормальную скорость.
        /// </summary>
        public void SetDangerSlowdown(bool active)
        {
            if (isDangerSlowdownActive == active)
            {
                return;
            }

            isDangerSlowdownActive = active;
            float target = active ? dangerPitch : NormalPitch;

            if (currentState != GameState.Victory)
            {
                TransitionMixerPitch(ref musicPitchRoutine, musicPitchParameter, target,
                    dangerPitchTransitionDuration, PitchChannel.Music);
            }

            TransitionMixerPitch(ref sfxPitchRoutine, sfxPitchParameter, target,
                dangerPitchTransitionDuration, PitchChannel.Sfx);
        }

        #endregion

        #region Scene Loading

        private void LoadScene(string sceneName, GameState stateAfterLoad)
        {
            if (isLoadingScene)
            {
                return;
            }

            if (string.IsNullOrEmpty(sceneName) || !Application.CanStreamedLevelBeLoaded(sceneName))
            {
                Debug.LogError($"[GameManager] Сцена '{sceneName}' не найдена в Build Profiles → Scene List.", this);
                return;
            }

            if (sceneName == arGameplaySceneName)
            {
                // Новый заход в уровень — следующее возвращение в меню снова с темой №1.
                IsPostFinalMenuSession = false;
                IsFinalResultActive = false;
            }

            StartCoroutine(LoadSceneRoutine(sceneName, stateAfterLoad));
        }

        private IEnumerator LoadSceneRoutine(string sceneName, GameState stateAfterLoad)
        {
            isLoadingScene = true;

            try
            {
                SceneLoadStarting?.Invoke(sceneName);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception, this);
            }

            // Кадр, чтобы отложенные Destroy (якоря AR) выполнились, пока менеджеры сцены ещё живы.
            yield return null;

            bool wasPaused = IsPaused;
            Time.timeScale = 1f;
            ResetAudioPitchImmediate();

            if (wasPaused)
            {
                PauseChanged?.Invoke(false);
            }

            SetState(GameState.Loading);
            LoadingProgressChanged?.Invoke(0f);

            AsyncOperation operation = SceneManager.LoadSceneAsync(sceneName, LoadSceneMode.Single);
            if (operation == null)
            {
                Debug.LogError($"[GameManager] Не удалось начать загрузку сцены '{sceneName}'.", this);
                isLoadingScene = false;
                SetState(GameState.MainMenu);
                yield break;
            }

            operation.allowSceneActivation = false;

            // Полоса загрузки: первая половина — сцена, вторая — звуки (предзагрузка до активации сцены).
            const float sceneShare = 0.5f;

            // Unity останавливает progress на 0.9, пока allowSceneActivation == false.
            while (operation.progress < 0.9f)
            {
                LoadingProgressChanged?.Invoke(Mathf.Clamp01(operation.progress / 0.9f) * sceneShare);
                yield return null;
            }

            // Предзагрузка ВСЕХ звуков следующей сцены, пока виден экран загрузки:
            // в уровне — всё, что звучит именно на этом уровне; в меню — темы меню.
            GameAudio gameAudio = GameAudio.Instance;
            if (gameAudio != null)
            {
                Action<float> report = p => LoadingProgressChanged?.Invoke(sceneShare + Mathf.Clamp01(p) * (1f - sceneShare));

                if (sceneName == arGameplaySceneName)
                {
                    yield return gameAudio.PreloadLevelAudio(CurrentLevel, report);
                }
                else
                {
                    yield return gameAudio.PreloadMenuAudio(report);
                }
            }

            LoadingProgressChanged?.Invoke(1f);
            operation.allowSceneActivation = true;

            while (!operation.isDone)
            {
                yield return null;
            }

            isLoadingScene = false;

            // Сцена могла уже сама выставить состояние в Start (например, Narrative после «Далее»).
            if (currentState == GameState.Loading)
            {
                SetState(stateAfterLoad);
            }
        }

        #endregion

        #region Audio Mixer Pitch

        private enum PitchChannel
        {
            Master,
            Music,
            Sfx
        }

        private void ResetAudioPitchImmediate()
        {
            StopPitchRoutine(ref masterPitchRoutine);
            StopPitchRoutine(ref musicPitchRoutine);
            StopPitchRoutine(ref sfxPitchRoutine);

            isDangerSlowdownActive = false;
            SetMixerPitchImmediate(masterPitchParameter, NormalPitch, ref currentMasterPitch);
            SetMixerPitchImmediate(musicPitchParameter, NormalPitch, ref currentMusicPitch);
            SetMixerPitchImmediate(sfxPitchParameter, NormalPitch, ref currentSfxPitch);
        }

        private void StopPitchRoutine(ref Coroutine routine)
        {
            if (routine != null)
            {
                StopCoroutine(routine);
                routine = null;
            }
        }

        private void TransitionMixerPitch(ref Coroutine routineSlot, string parameter, float targetPitch,
            float duration, PitchChannel channel)
        {
            StopPitchRoutine(ref routineSlot);

            if (audioMixer == null || string.IsNullOrEmpty(parameter))
            {
                ApplyPitch(parameter, targetPitch, channel);
                return;
            }

            routineSlot = StartCoroutine(PitchRoutine(parameter, targetPitch, duration, channel));
        }

        private IEnumerator PitchRoutine(string parameter, float targetPitch, float duration, PitchChannel channel)
        {
            float startPitch = GetCachedPitch(channel);

            if (duration > 0f)
            {
                float elapsed = 0f;
                while (elapsed < duration)
                {
                    // unscaledDeltaTime — работает при Time.timeScale == 0.
                    elapsed += Time.unscaledDeltaTime;
                    float t = Mathf.Clamp01(elapsed / duration);
                    float smoothT = t * t * (3f - 2f * t);
                    ApplyPitch(parameter, Mathf.Lerp(startPitch, targetPitch, smoothT), channel);
                    yield return null;
                }
            }

            ApplyPitch(parameter, targetPitch, channel);

            switch (channel)
            {
                case PitchChannel.Master:
                    masterPitchRoutine = null;
                    break;
                case PitchChannel.Music:
                    musicPitchRoutine = null;
                    break;
                default:
                    sfxPitchRoutine = null;
                    break;
            }
        }

        private float GetCachedPitch(PitchChannel channel)
        {
            switch (channel)
            {
                case PitchChannel.Master:
                    return currentMasterPitch;
                case PitchChannel.Music:
                    return currentMusicPitch;
                default:
                    return currentSfxPitch;
            }
        }

        private void ApplyPitch(string parameter, float pitch, PitchChannel channel)
        {
            switch (channel)
            {
                case PitchChannel.Master:
                    SetMixerPitchImmediate(parameter, pitch, ref currentMasterPitch);
                    break;
                case PitchChannel.Music:
                    SetMixerPitchImmediate(parameter, pitch, ref currentMusicPitch);
                    break;
                default:
                    SetMixerPitchImmediate(parameter, pitch, ref currentSfxPitch);
                    break;
            }
        }

        private void SetMixerPitchImmediate(string parameter, float pitch, ref float cache)
        {
            cache = pitch;

            if (audioMixer == null || string.IsNullOrEmpty(parameter))
            {
                return;
            }

            if (!audioMixer.SetFloat(parameter, pitch) && missingMixerParameters.Add(parameter))
            {
                Debug.LogWarning($"[GameManager] Exposed-параметр '{parameter}' не найден в AudioMixer '{audioMixer.name}'.", this);
            }
        }

        #endregion
    }
}
