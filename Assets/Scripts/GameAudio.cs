using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.SceneManagement;
using AetherOutpost.Gameplay;

namespace AetherOutpost.Core
{
    /// <summary>
    /// ЕДИНЫЙ центр звука игры. Висит на том же объекте, что и GameManager (префаб GameManager, DontDestroyOnLoad).
    /// Здесь назначаются ВСЕ 16 музыкальных треков и общие эффекты (SFX №1, 5, 6, 11).
    /// Эффекты, привязанные к объектам (SFX №2, 3, 4 — Девайс; №7 — батарейка; №8, 9, 10 — враги), лежат в своих префабах.
    ///
    /// ПРЕДЗАГРУЗКА (чтобы ничего не подвисало):
    ///  • звуки меню (№1–№4, SFX №1) загружаются при запуске игры, ДО показа меню (экран загрузки меню);
    ///  • звуки уровня (музыка уровня + SFX + звуки из префабов Девайса, батарейки и врагов ЭТОГО уровня)
    ///    загружаются на экране загрузки уровня, ДО активации сцены.
    /// Для импорта клипов: «Load In Background» ✓, «Preload Audio Data» ✗ — загрузкой управляет этот компонент.
    ///
    /// Музыкальные слои (все 2D, выход — группа Music):
    ///  • Меню (кроссфейд):  №1 тема меню / №2 сюжетный фрейм / №3 тема после финала.
    ///  • Переход:           №4 «Приступить к расследованию» (без loop, звучит и во время загрузки).
    ///  • Старт уровня:      №5 (уровни 1–2) / №6 (уровень 3), без loop.
    ///  • Эмбиент уровня:    №7, loop, весь уровень.
    ///  • Фаза снимков:      №8–№13, loop (первые k снимков / последние m снимков уровня).
    ///  • Опасность:         №14, loop, пока у Девайса ровно 1 HP.
    ///  • Финал уровня:      №15 последний снимок / №16 последний удар по Девайсу, без loop.
    /// Меню управляется автоматически по состояниям GameManager; уровень — через LevelAudioBridge в сцене ARGameplay.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(GameManager))]
    public sealed class GameAudio : MonoBehaviour
    {
        public static GameAudio Instance { get; private set; }

        #region Inspector — Mixer

        [Header("Mixer Groups")]
        [Tooltip("Группа Music из MainMixer.")]
        [SerializeField] private AudioMixerGroup musicGroup;
        [Tooltip("Группа SFX из MainMixer.")]
        [SerializeField] private AudioMixerGroup sfxGroup;

        #endregion

        #region Inspector — Music №1–16

        [Header("Music №1 — Тема главного меню (меню, настройки, выбор уровня) · LOOP")]
        [SerializeField] private AudioClip music01;

        [Header("Music №2 — Сюжетный текст перед уровнем · LOOP")]
        [SerializeField] private AudioClip music02;

        [Header("Music №3 — Тема после финала (вся сцена меню после 3-го уровня) · LOOP")]
        [SerializeField] private AudioClip music03;

        [Header("Music №4 — «Приступить к расследованию» (и загрузка) · без loop")]
        [SerializeField] private AudioClip music04;

        [Header("Music №5 — Старт уровней 1 и 2 · без loop")]
        [SerializeField] private AudioClip music05;

        [Header("Music №6 — Старт уровня 3 · без loop")]
        [SerializeField] private AudioClip music06;

        [Header("Music №7 — Главный эмбиент уровня (весь уровень) · LOOP")]
        [SerializeField] private AudioClip music07;

        [Header("Music №8 — Уровень 1: первые 5 снимков · LOOP")]
        [SerializeField] private AudioClip music08;

        [Header("Music №9 — Уровень 1: последние 2 снимка · LOOP")]
        [SerializeField] private AudioClip music09;

        [Header("Music №10 — Уровень 2: первые 8 снимков · LOOP")]
        [SerializeField] private AudioClip music10;

        [Header("Music №11 — Уровень 2: последние 3 снимка · LOOP")]
        [SerializeField] private AudioClip music11;

        [Header("Music №12 — Уровень 3: первые 12 снимков · LOOP")]
        [SerializeField] private AudioClip music12;

        [Header("Music №13 — Уровень 3: последние 7 снимков · LOOP")]
        [SerializeField] private AudioClip music13;

        [Header("Music №14 — У Девайса ровно 1 HP · LOOP")]
        [SerializeField] private AudioClip music14;

        [Header("Music №15 — Последний снимок (победа) · без loop")]
        [SerializeField] private AudioClip music15;

        [Header("Music №16 — Последний удар по Девайсу (поражение) · без loop")]
        [SerializeField] private AudioClip music16;

        #endregion

        #region Inspector — Shared SFX

        [Header("SFX №1 — Нажатие любой кнопки (кроме «Вспышки») и слайдеры")]
        [SerializeField] private AudioClip sfx01;

        [Header("SFX №5 — Вспышка камеры")]
        [SerializeField] private AudioClip sfx05;

        [Header("SFX №6 — Щелчок камеры без заряда")]
        [SerializeField] private AudioClip sfx06;

        [Header("SFX №11 — Урон Девайсу (1-я и 2-я атака)")]
        [SerializeField] private AudioClip sfx11;

        #endregion

        #region Inspector — Preload

        [Header("Preload: префабы со своими звуками (SFX №2–4, №7, №8–10)")]
        [Tooltip("Префаб Device (SFX №2, №3, №4).")]
        [SerializeField] private GameObject devicePrefab;
        [Tooltip("Префаб батарейки (SFX №7).")]
        [SerializeField] private GameObject batteryPrefab;
        [Tooltip("Префаб NormalEnemy (SFX №8).")]
        [SerializeField] private GameObject normalEnemyPrefab;
        [Tooltip("Префаб ToughEnemy (SFX №9).")]
        [SerializeField] private GameObject toughEnemyPrefab;
        [Tooltip("Префаб SpiralEnemy (SFX №10).")]
        [SerializeField] private GameObject spiralEnemyPrefab;
        [Tooltip("Максимальное ожидание загрузки звуков, секунды (страховка от зависания экрана загрузки).")]
        [SerializeField, Min(1f)] private float preloadTimeout = 30f;
        [Tooltip("На экране загрузки уровня один раз отрисовать префабы этого уровня скрытой камерой, " +
                 "чтобы первое появление врага/батарейки на телефоне не подвисало (шейдеры, меши, текстуры).")]
        [SerializeField] private bool warmUpLevelPrefabs = true;

        #endregion

        #region Inspector — Levels & Fades

        [Header("Volumes")]
        [SerializeField, Range(0f, 1f)] private float menuMusicVolume = 1f;
        [SerializeField, Range(0f, 1f)] private float stingerVolume = 1f;
        [SerializeField, Range(0f, 1f)] private float levelAmbientVolume = 1f;
        [SerializeField, Range(0f, 1f)] private float phaseAmbientVolume = 1f;
        [SerializeField, Range(0f, 1f)] private float dangerAmbientVolume = 1f;
        [SerializeField, Range(0f, 1f)] private float sfxVolume = 1f;

        [Header("Fades (секунды)")]
        [SerializeField, Min(0f)] private float menuCrossFade = 1.2f;
        [SerializeField, Min(0f)] private float music02FadeOutOnBegin = 0.3f;
        [SerializeField, Min(0f)] private float phaseCrossFade = 1.5f;
        [SerializeField, Min(0f)] private float layerFadeIn = 1.0f;
        [SerializeField, Min(0f)] private float layerFadeOut = 0.6f;
        [Tooltip("Если Music №4 ещё звучит, когда начинается Music №5/№6 — за сколько секунд её убрать.")]
        [SerializeField, Min(0f)] private float music04FadeOutOnLevelStart = 1.0f;

        [Header("Speed Exceptions")]
        [Tooltip("Красное поле замедляет музыку на 33% через микшер. Music №14 написан под это состояние — " +
                 "компенсировать замедление, чтобы он звучал так, как записан.")]
        [SerializeField] private bool playMusic14AtOriginalSpeed = true;
        [Tooltip("Music №15 и №16 — исключения: НИКОГДА не замедляются (ни опасностью, ни победой, ни паузой).")]
        [SerializeField] private bool playEndTracksAtOriginalSpeed = true;

        #endregion

        private readonly Dictionary<AudioSource, Coroutine> fades = new Dictionary<AudioSource, Coroutine>();

        private AudioSource menuA;
        private AudioSource menuB;
        private AudioSource activeMenu;
        private AudioSource transitionStinger;   // №4
        private AudioSource levelStartStinger;   // №5 / №6
        private AudioSource endStinger;          // №15 / №16
        private AudioSource levelAmbient;        // №7
        private AudioSource phaseA;
        private AudioSource phaseB;
        private AudioSource activePhase;         // №8–№13
        private AudioSource dangerAmbient;       // №14

        private GameManager gameManager;
        private bool isPrimaryInstance;
        private bool levelMusicActive;
        private int phaseLevel;
        private int phaseFirstCount;
        private bool phaseIsSecond;
        private bool isMenuAudioReady;
        private bool hasPendingMenuState;
        private GameState pendingMenuState;

        public AudioMixerGroup MusicGroup => musicGroup;
        public AudioMixerGroup SfxGroup => sfxGroup;
        public float SfxVolume => sfxVolume;

        public AudioClip Sfx01ButtonClick => sfx01;
        public AudioClip Sfx05Flash => sfx05;
        public AudioClip Sfx06EmptyClick => sfx06;

        /// <summary>Звуки меню загружены — меню можно показывать.</summary>
        public bool IsMenuAudioReady => isMenuAudioReady;

        /// <summary>Прогресс стартовой загрузки звуков меню 0..1.</summary>
        public float MenuPreloadProgress { get; private set; }
        public AudioClip Sfx11DeviceDamage => sfx11;

        #region Lifecycle

        private void Awake()
        {
            // Дубликат GameManager (префаб в ARGameplay при входе из меню) удаляет свой объект — не регистрируемся.
            if (Instance != null && Instance != this)
            {
                enabled = false;
                return;
            }

            Instance = this;
            isPrimaryInstance = true;

            menuA = CreateSource("Music_Menu_A", true);
            menuB = CreateSource("Music_Menu_B", true);
            activeMenu = menuA;

            transitionStinger = CreateSource("Music_04_Transition", false);
            levelStartStinger = CreateSource("Music_05_06_LevelStart", false);
            endStinger = CreateSource("Music_15_16_LevelEnd", false);
            levelAmbient = CreateSource("Music_07_LevelAmbient", true);
            phaseA = CreateSource("Music_08_13_Phase_A", true);
            phaseB = CreateSource("Music_08_13_Phase_B", true);
            activePhase = phaseA;
            dangerAmbient = CreateSource("Music_14_Danger", true);
        }

        private void Start()
        {
            if (!isPrimaryInstance)
            {
                return;
            }

            gameManager = GameManager.Instance;
            if (gameManager == null)
            {
                return;
            }

            gameManager.StateChanged += OnStateChanged;
            gameManager.SceneLoadStarting += OnSceneLoadStarting;

            // Звуки меню загружаются ДО показа меню (MainMenuController ждёт IsMenuAudioReady).
            StartCoroutine(BootPreloadRoutine());
        }

        private IEnumerator BootPreloadRoutine()
        {
            yield return PreloadMenuAudio(p => MenuPreloadProgress = p);

            // Состояние, выставленное GameManager до окончания загрузки, применяем сейчас.
            ApplyMenuState(hasPendingMenuState ? pendingMenuState : gameManager.CurrentState);
            hasPendingMenuState = false;
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
            }

            if (gameManager != null)
            {
                gameManager.StateChanged -= OnStateChanged;
                gameManager.SceneLoadStarting -= OnSceneLoadStarting;
            }
        }

        private void Update()
        {
            if (!isPrimaryInstance || dangerAmbient == null)
            {
                return;
            }

            float musicPitch = gameManager != null ? Mathf.Max(0.1f, gameManager.CurrentMusicPitch) : 1f;
            float masterPitch = gameManager != null ? Mathf.Max(0.1f, gameManager.CurrentMasterPitch) : 1f;

            // №14: компенсируем замедление группы Music (−33% при красном поле) — pitch источника × pitch группы = 1.
            dangerAmbient.pitch = playMusic14AtOriginalSpeed ? 1f / musicPitch : 1f;

            // №15 / №16: исключения — компенсируем ВСЁ замедление (группа Music + Master на паузе).
            endStinger.pitch = playEndTracksAtOriginalSpeed ? 1f / (musicPitch * masterPitch) : 1f;
        }

        #endregion

        #region Menu (Music №1–№4)

        private void OnStateChanged(GameState previous, GameState current)
        {
            ApplyMenuState(current);
        }

        private void ApplyMenuState(GameState state)
        {
            if (gameManager == null || SceneManager.GetActiveScene().name != gameManager.MainMenuSceneName)
            {
                return;
            }

            if (!isMenuAudioReady)
            {
                hasPendingMenuState = true;
                pendingMenuState = state;
                return;
            }

            switch (state)
            {
                case GameState.MainMenu:
                case GameState.Boot:
                    // После финала №3 полностью берёт роль №1 до конца этого визита в меню.
                    PlayMenuBed(gameManager.IsPostFinalMenuSession && music03 != null ? music03 : music01);
                    break;

                case GameState.Narrative:
                    PlayMenuBed(gameManager.IsFinalResultActive && music03 != null ? music03 : music02);
                    break;
            }
        }

        private void OnSceneLoadStarting(string targetScene)
        {
            if (gameManager == null)
            {
                return;
            }

            bool fromMenu = SceneManager.GetActiveScene().name == gameManager.MainMenuSceneName;
            bool toLevel = targetScene == gameManager.ArGameplaySceneName;

            if (fromMenu && toLevel)
            {
                // «Приступить к расследованию»: №2 прерывается, №4 звучит и во время загрузки.
                StopMenuBed(music02FadeOutOnBegin);
                PlayOneShotLayer(transitionStinger, music04);
                return;
            }

            if (!fromMenu)
            {
                // Выход из уровня (рестарт / «В Меню» / «Далее») — вся музыка уровня затихает.
                StopLevelMusic(layerFadeOut, includeEndStingers: true);
            }
        }

        private void PlayMenuBed(AudioClip clip)
        {
            if (clip == null)
            {
                return;
            }

            if (activeMenu.clip == clip && activeMenu.isPlaying)
            {
                FadeTo(activeMenu, menuMusicVolume, menuCrossFade, false);
                return;
            }

            AudioSource from = activeMenu;
            AudioSource to = activeMenu == menuA ? menuB : menuA;

            to.clip = clip;
            to.volume = 0f;
            to.Play();
            activeMenu = to;

            FadeTo(to, menuMusicVolume, menuCrossFade, false);
            FadeTo(from, 0f, menuCrossFade, true);
        }

        private void StopMenuBed(float fade)
        {
            FadeTo(menuA, 0f, fade, true);
            FadeTo(menuB, 0f, fade, true);
        }

        #endregion

        #region Level (Music №5–№16) — вызывается из LevelAudioBridge

        /// <summary>Сцена уровня готова: №5 (ур. 1–2) или №6 (ур. 3) + постоянный эмбиент №7.</summary>
        public void StartLevelMusic(int levelNumber)
        {
            StopMenuBed(layerFadeOut);
            StopLevelMusic(0f, includeEndStingers: true, includeTransition: false);

            if (transitionStinger.isPlaying)
            {
                FadeTo(transitionStinger, 0f, music04FadeOutOnLevelStart, true);
            }

            PlayOneShotLayer(levelStartStinger, levelNumber >= 3 ? music06 : music05);
            StartLoopLayer(levelAmbient, music07, levelAmbientVolume, layerFadeIn);

            levelMusicActive = true;
            phaseLevel = levelNumber;
            phaseIsSecond = false;
        }

        /// <summary>Начался геймплей (после реплик): эмбиент первой фазы снимков.</summary>
        public void StartPhotoPhase(int levelNumber, int firstPhaseCount)
        {
            phaseLevel = levelNumber;
            phaseFirstCount = firstPhaseCount;
            phaseIsSecond = false;
            CrossFadePhase(GetPhaseClip(levelNumber, second: false));
        }

        /// <summary>Сделан снимок: переключение на эмбиент последних снимков, когда первые k сделаны.</summary>
        public void UpdatePhotoProgress(int photosTaken, int targetPhotos)
        {
            if (!levelMusicActive || photosTaken >= targetPhotos)
            {
                return;
            }

            bool second = photosTaken >= phaseFirstCount;
            if (second != phaseIsSecond)
            {
                phaseIsSecond = second;
                CrossFadePhase(GetPhaseClip(phaseLevel, second));
            }
        }

        /// <summary>У Девайса ровно 1 HP → №14, иначе №14 выключается.</summary>
        public void SetDeviceCritical(bool critical)
        {
            if (critical && levelMusicActive)
            {
                StartLoopLayer(dangerAmbient, music14, dangerAmbientVolume, layerFadeIn);
            }
            else
            {
                FadeTo(dangerAmbient, 0f, layerFadeOut, true);
            }
        }

        /// <summary>Последний снимок: эмбиенты фаз и №14 уходят, звучит №15. Главный эмбиент №7 продолжает играть.</summary>
        public void OnLastPhoto()
        {
            FadeTo(phaseA, 0f, layerFadeOut, true);
            FadeTo(phaseB, 0f, layerFadeOut, true);
            FadeTo(dangerAmbient, 0f, layerFadeOut, true);
            PlayOneShotLayer(endStinger, music15);
            levelMusicActive = false;
        }

        /// <summary>Последний удар: вся фоновая музыка уровня полностью останавливается, звучит №16.</summary>
        public void OnDeviceDestroyed()
        {
            StopLevelMusic(0f, includeEndStingers: true);
            PlayOneShotLayer(endStinger, music16);
        }

        /// <summary>Остановить всю музыку уровня.</summary>
        public void StopLevelMusic(float fade, bool includeEndStingers, bool includeTransition = true)
        {
            levelMusicActive = false;
            FadeTo(levelAmbient, 0f, fade, true);
            FadeTo(phaseA, 0f, fade, true);
            FadeTo(phaseB, 0f, fade, true);
            FadeTo(dangerAmbient, 0f, fade, true);
            FadeTo(levelStartStinger, 0f, fade, true);

            if (includeTransition)
            {
                FadeTo(transitionStinger, 0f, fade, true);
            }

            if (includeEndStingers)
            {
                FadeTo(endStinger, 0f, fade, true);
            }
        }

        private AudioClip GetPhaseClip(int levelNumber, bool second)
        {
            switch (levelNumber)
            {
                case 1:
                    return second ? music09 : music08;
                case 2:
                    return second ? music11 : music10;
                default:
                    return second ? music13 : music12;
            }
        }

        private void CrossFadePhase(AudioClip clip)
        {
            AudioSource from = activePhase;
            AudioSource to = activePhase == phaseA ? phaseB : phaseA;

            FadeTo(from, 0f, phaseCrossFade, true);

            if (clip == null)
            {
                return;
            }

            to.clip = clip;
            to.volume = 0f;
            to.Play();
            activePhase = to;
            FadeTo(to, phaseAmbientVolume, phaseCrossFade, false);
        }

        #endregion

        #region Preload

        /// <summary>Загрузка звуков меню: Music №1–№4 и SFX №1.</summary>
        public IEnumerator PreloadMenuAudio(Action<float> progress)
        {
            var clips = new List<AudioClip> { music01, music02, music03, music04, sfx01 };
            yield return PreloadClips(clips, progress, "меню");
            isMenuAudioReady = true;
        }

        /// <summary>
        /// Загрузка всех звуков, используемых на уровне: музыка №4–№7, фазы снимков ЭТОГО уровня, №14–№16,
        /// SFX №1, 5, 6, 11 и звуки из префабов Девайса, батарейки и врагов, которые встречаются на этом уровне.
        /// </summary>
        public IEnumerator PreloadLevelAudio(LevelDefinition level, Action<float> progress)
        {
            int levelNumber = level != null ? level.LevelNumber : 1;

            var clips = new List<AudioClip>
            {
                music04, levelNumber >= 3 ? music06 : music05, music07,
                GetPhaseClip(levelNumber, false), GetPhaseClip(levelNumber, true),
                music14, music15, music16,
                sfx01, sfx05, sfx06, sfx11
            };

            // Префабы ТЕКУЩЕГО уровня: их звуки грузятся вместе с музыкой, визуал прогревается следом.
            var levelPrefabs = new List<GameObject> { devicePrefab, batteryPrefab, normalEnemyPrefab };

            if (level == null || level.ToughChancePercent > 0)
            {
                levelPrefabs.Add(toughEnemyPrefab);
            }

            if (level == null || level.SpiralChancePercent > 0 || level.FinalSpiralEnemies > 0)
            {
                levelPrefabs.Add(spiralEnemyPrefab);
            }

            for (int i = 0; i < levelPrefabs.Count; i++)
            {
                AddPrefabClips(clips, levelPrefabs[i]);
            }

            // 0..85% — звуки, 85..100% — прогрев визуала префабов (шейдеры, меши, текстуры).
            const float audioShare = 0.85f;
            yield return PreloadClips(clips, p => progress?.Invoke(p * audioShare), $"уровня {levelNumber}");

            if (warmUpLevelPrefabs)
            {
                yield return PrefabWarmup.WarmUp(levelPrefabs, p => progress?.Invoke(audioShare + p * (1f - audioShare)));
            }

            progress?.Invoke(1f);
        }

        private static void AddPrefabClips(List<AudioClip> clips, GameObject prefab)
        {
            if (prefab == null)
            {
                return;
            }

            AudioSource[] sources = prefab.GetComponentsInChildren<AudioSource>(true);
            for (int i = 0; i < sources.Length; i++)
            {
                if (sources[i] != null && sources[i].clip != null)
                {
                    clips.Add(sources[i].clip);
                }
            }
        }

        private IEnumerator PreloadClips(List<AudioClip> requested, Action<float> progress, string label)
        {
            var clips = new List<AudioClip>();
            for (int i = 0; i < requested.Count; i++)
            {
                if (requested[i] != null && !clips.Contains(requested[i]))
                {
                    clips.Add(requested[i]);
                }
            }

            if (clips.Count == 0)
            {
                progress?.Invoke(1f);
                yield break;
            }

            for (int i = 0; i < clips.Count; i++)
            {
                if (clips[i].loadState == AudioDataLoadState.Unloaded)
                {
                    clips[i].LoadAudioData();
                }
            }

            float started = Time.realtimeSinceStartup;
            while (true)
            {
                int done = 0;
                for (int i = 0; i < clips.Count; i++)
                {
                    AudioDataLoadState stateOfClip = clips[i].loadState;
                    if (stateOfClip == AudioDataLoadState.Loaded || stateOfClip == AudioDataLoadState.Failed)
                    {
                        done++;
                    }
                }

                progress?.Invoke((float)done / clips.Count);

                if (done >= clips.Count)
                {
                    break;
                }

                if (Time.realtimeSinceStartup - started > preloadTimeout)
                {
                    Debug.LogWarning($"[GameAudio] Предзагрузка звуков {label} не уложилась в {preloadTimeout} с — продолжаем.", this);
                    break;
                }

                yield return null;
            }

            for (int i = 0; i < clips.Count; i++)
            {
                if (clips[i].loadState == AudioDataLoadState.Failed)
                {
                    Debug.LogWarning($"[GameAudio] Не удалось загрузить клип «{clips[i].name}».", clips[i]);
                }
            }

            Debug.Log($"[GameAudio] Звуки {label} загружены: {clips.Count} клипов за {Time.realtimeSinceStartup - started:F2} с.", this);
        }

        #endregion

        #region SFX

        /// <summary>2D-эффект (вспышка, щелчок) в группу SFX.</summary>
        public void PlaySfx2D(AudioClip clip, float volumeScale = 1f)
        {
            if (clip == null)
            {
                return;
            }

            Vector3 position = Camera.main != null ? Camera.main.transform.position : Vector3.zero;
            SfxPlayer.PlayAt(clip, position, sfxGroup, sfxVolume * volumeScale, 0f);
        }

        /// <summary>Объёмный эффект в точке мира (урон Девайсу) в группу SFX.</summary>
        public void PlaySfxAt(AudioClip clip, Vector3 position, float spatialBlend = 0.8f, float volumeScale = 1f)
        {
            SfxPlayer.PlayAt(clip, position, sfxGroup, sfxVolume * volumeScale, spatialBlend);
        }

        #endregion

        #region Source helpers

        private AudioSource CreateSource(string sourceName, bool loop)
        {
            var child = new GameObject(sourceName);
            child.transform.SetParent(transform, false);

            var source = child.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.loop = loop;
            source.spatialBlend = 0f;
            source.volume = 0f;
            source.priority = 32;
            source.outputAudioMixerGroup = musicGroup;
            return source;
        }

        private void PlayOneShotLayer(AudioSource source, AudioClip clip)
        {
            if (clip == null)
            {
                return;
            }

            StopFade(source);
            source.Stop();
            source.clip = clip;
            source.loop = false;
            source.volume = stingerVolume;
            source.Play();
        }

        private void StartLoopLayer(AudioSource source, AudioClip clip, float volume, float fadeIn)
        {
            if (clip == null)
            {
                return;
            }

            if (source.clip == clip && source.isPlaying)
            {
                FadeTo(source, volume, fadeIn, false);
                return;
            }

            StopFade(source);
            source.clip = clip;
            source.loop = true;
            source.volume = 0f;
            source.Play();
            FadeTo(source, volume, fadeIn, false);
        }

        private void FadeTo(AudioSource source, float target, float duration, bool stopAtZero)
        {
            if (source == null)
            {
                return;
            }

            StopFade(source);

            if (!source.isPlaying && target <= 0f)
            {
                source.volume = 0f;
                return;
            }

            if (duration <= 0f || !isActiveAndEnabled)
            {
                source.volume = target;
                if (stopAtZero && target <= 0f)
                {
                    source.Stop();
                }

                return;
            }

            fades[source] = StartCoroutine(FadeRoutine(source, target, duration, stopAtZero));
        }

        private void StopFade(AudioSource source)
        {
            if (fades.TryGetValue(source, out Coroutine routine) && routine != null)
            {
                StopCoroutine(routine);
            }

            fades.Remove(source);
        }

        private IEnumerator FadeRoutine(AudioSource source, float target, float duration, bool stopAtZero)
        {
            float start = source.volume;
            float elapsed = 0f;

            while (elapsed < duration)
            {
                // unscaled — фейды идут и на паузе, и во время загрузки.
                elapsed += Time.unscaledDeltaTime;
                source.volume = Mathf.Lerp(start, target, Mathf.Clamp01(elapsed / duration));
                yield return null;
            }

            source.volume = target;
            if (stopAtZero && target <= 0f)
            {
                source.Stop();
            }

            fades.Remove(source);
        }

        #endregion
    }
}
