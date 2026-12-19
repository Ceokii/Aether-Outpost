using System;
using System.Collections;
using System.Collections.Generic;
using AetherOutpost.Core;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.Management;

namespace AetherOutpost.Gameplay
{
    /// <summary>
    /// Надёжный старт и остановка AR при каждом входе/выходе из сцены ARGameplay
    /// (из меню, «Начать Заново», «Далее», «В Меню»).
    ///
    /// СТАРТ (после полной загрузки сцены):
    ///  1) ждём GameManager.IsLoadingScene == false — старые сцены (и старое окружение симуляции) выгружены;
    ///  2) перезапускаем XR-загрузчик: Stop → Deinitialize → Initialize → Start (свежие подсистемы);
    ///  3) СНАЧАЛА включаем XR Origin (и всё, что не AR Session), ждём кадр —
    ///     затем включаем AR Session. Подсистема сессии в Start ищет XROrigin через FindAnyObjectByType,
    ///     поэтому к этому моменту XR Origin обязан быть активным (иначе «An XR Origin is required»);
    ///  4) проверяем, что XR Origin и его камера найдены, и сообщаем Ready.
    ///  Пока XR Origin выключен, работает временный AudioListener (нет предупреждения «no audio listeners»).
    ///
    /// ОСТАНОВКА (GameManager.SceneLoadStarting — сцена ещё жива):
    ///  удаляем все ARAnchor (пока ARAnchorManager существует — иначе MissingReferenceException при выгрузке)
    ///  и выключаем AR Session, чтобы сессия остановилась штатно, а не в случайном порядке OnDestroy.
    /// </summary>
    [DefaultExecutionOrder(-10000)]
    [DisallowMultipleComponent]
    public sealed class ARSessionBootstrapper : MonoBehaviour
    {
        [Tooltip("Объекты AR Session и XR Origin (Mobile AR). Порядок не важен. Сохраните их в сцене выключенными.")]
        [SerializeField] private GameObject[] arObjects = Array.Empty<GameObject>();

        [Tooltip("Перезапускать XR-загрузчик при каждом входе в сцену. Обязательно для XR Simulation.")]
        [SerializeField] private bool restartXrLoader = true;

        [Tooltip("Сколько кадров подождать после окончания загрузки сцены.")]
        [SerializeField, Range(0, 10)] private int framesToWaitAfterLoad = 1;

        [Tooltip("Временный AudioListener, пока камера XR Origin выключена.")]
        [SerializeField] private bool useTemporaryAudioListener = true;

        [SerializeField] private bool logSteps = true;

        private readonly List<GameObject> sessionObjects = new List<GameObject>();
        private readonly List<GameObject> originObjects = new List<GameObject>();
        private AudioListener temporaryListener;
        private GameManager gameManager;
        private bool isShuttingDown;

        public bool IsReady { get; private set; }

        /// <summary>AR запущен: подсистемы свежие, XR Origin и AR Session включены (в правильном порядке).</summary>
        public event Action Ready;

        #region Lifecycle

        private void Awake()
        {
            SortArObjects();

            // Подстраховка: если объекты сохранены включёнными — выключаем до того,
            // как их OnEnable успеет стартовать сессию во время загрузки сцены.
            for (int i = 0; i < arObjects.Length; i++)
            {
                if (arObjects[i] != null && arObjects[i].activeSelf)
                {
                    Debug.LogWarning($"[ARSessionBootstrapper] '{arObjects[i].name}' сохранён включённым. " +
                                     "Выключите его в сцене (галочка у имени объекта).", arObjects[i]);
                    arObjects[i].SetActive(false);
                }
            }

            if (useTemporaryAudioListener && FindAnyObjectByType<AudioListener>() == null)
            {
                temporaryListener = gameObject.AddComponent<AudioListener>();
            }
        }

        private void OnEnable()
        {
            gameManager = GameManager.Instance;
            if (gameManager != null)
            {
                gameManager.SceneLoadStarting += OnSceneLoadStarting;
            }
        }

        private void OnDisable()
        {
            if (gameManager != null)
            {
                gameManager.SceneLoadStarting -= OnSceneLoadStarting;
            }
        }

        private IEnumerator Start()
        {
            // OnEnable мог выполниться раньше Awake GameManager (прямой запуск сцены) — подписываемся повторно.
            if (gameManager == null && GameManager.Instance != null)
            {
                gameManager = GameManager.Instance;
                gameManager.SceneLoadStarting += OnSceneLoadStarting;
            }

            // 1. Ждём, пока LoadSceneAsync полностью завершится (включая выгрузку старых сцен).
            while (gameManager != null && gameManager.IsLoadingScene)
            {
                yield return null;
            }

            for (int i = 0; i < framesToWaitAfterLoad; i++)
            {
                yield return null;
            }

            // 2. Свежие XR-подсистемы.
            if (restartXrLoader)
            {
                yield return RestartXrLoader();
            }

            if (isShuttingDown)
            {
                yield break;
            }

            // Временный слушатель уходит ДО включения камеры — двух AudioListener одновременно не будет.
            RemoveTemporaryListener();

            // 3a. Сначала XR Origin — его камера, AudioListener, ARPlaneManager, ARRaycastManager.
            for (int i = 0; i < originObjects.Count; i++)
            {
                originObjects[i].SetActive(true);
            }

            // Кадр: Awake/OnEnable XROrigin и менеджеров гарантированно отработали.
            yield return null;

            XROrigin origin = FindAnyObjectByType<XROrigin>();
            if (origin == null || origin.Camera == null)
            {
                Debug.LogError("[ARSessionBootstrapper] После включения XR Origin не найден XROrigin или его Camera. " +
                               "Проверьте, что объект XR Origin (Mobile AR) добавлен в список Ar Objects.", this);
            }

            // 3b. Только теперь AR Session — подсистема сессии найдёт активный XR Origin.
            // Рисуем с 60 FPS, а не с частотой камеры (30) — см. PerformanceBootstrap.
            PerformanceBootstrap.ConfigureArSessions();
            for (int i = 0; i < sessionObjects.Count; i++)
            {
                sessionObjects[i].SetActive(true);
            }

            yield return null;
            PerformanceBootstrap.Apply();

            IsReady = true;
            Log($"AR готов (XR Origin: {(origin != null ? origin.name : "—")}).");
            Ready?.Invoke();
        }

        private void OnDestroy()
        {
            RemoveTemporaryListener();
        }

        #endregion

        #region Shutdown before scene change

        private void OnSceneLoadStarting(string nextSceneName)
        {
            isShuttingDown = true;
            IsReady = false;

            // Якоря удаляем, пока ARAnchorManager жив (Destroy выполнится в конце этого кадра;
            // GameManager ждёт кадр до начала загрузки).
            ARAnchor[] anchors = FindObjectsByType<ARAnchor>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            for (int i = 0; i < anchors.Length; i++)
            {
                if (anchors[i] != null)
                {
                    Destroy(anchors[i]);
                }
            }

            // Штатная остановка сессии (OnDisable → subsystem.Stop).
            for (int i = 0; i < sessionObjects.Count; i++)
            {
                if (sessionObjects[i] != null)
                {
                    sessionObjects[i].SetActive(false);
                }
            }

            Log($"Остановка AR перед загрузкой сцены «{nextSceneName}» (якорей удалено: {anchors.Length}).");
        }

        #endregion

        #region XR Loader

        private IEnumerator RestartXrLoader()
        {
            XRGeneralSettings settings = XRGeneralSettings.Instance;
            if (settings == null || settings.Manager == null)
            {
                Debug.LogError("[ARSessionBootstrapper] XRGeneralSettings не найдены. Проверьте Project Settings → XR Plug-in Management.", this);
                yield break;
            }

            XRManagerSettings manager = settings.Manager;

            if (manager.activeLoader != null)
            {
                Log($"Остановка загрузчика {manager.activeLoader.name}.");
                manager.activeLoader.Stop();
                manager.activeLoader.Deinitialize();

                // Даём асинхронной выгрузке старой сцены окружения начаться.
                yield return null;

                if (!manager.activeLoader.Initialize())
                {
                    Debug.LogError($"[ARSessionBootstrapper] Не удалось инициализировать {manager.activeLoader.name}.", this);
                    yield break;
                }
            }
            else
            {
                // «Initialize XR on Startup» выключен — инициализируем через менеджер.
                Log("Активного загрузчика нет — InitializeLoader().");
                yield return manager.InitializeLoader();

                if (manager.activeLoader == null)
                {
                    Debug.LogError("[ARSessionBootstrapper] Ни один XR-загрузчик не инициализировался. " +
                                   "Включите XR Simulation (PC) / Google ARCore (Android) в XR Plug-in Management.", this);
                    yield break;
                }
            }

            manager.activeLoader.Start();
            Log($"Загрузчик {manager.activeLoader.name} перезапущен.");
        }

        #endregion

        #region Helpers

        /// <summary>
        /// Делит объекты на «сессию» (содержат ARSession) и «всё остальное» (XR Origin и пр.).
        /// Порядок в инспекторе больше не важен.
        /// </summary>
        private void SortArObjects()
        {
            sessionObjects.Clear();
            originObjects.Clear();

            for (int i = 0; i < arObjects.Length; i++)
            {
                GameObject go = arObjects[i];
                if (go == null)
                {
                    continue;
                }

                if (go.GetComponentInChildren<ARSession>(true) != null)
                {
                    sessionObjects.Add(go);
                }
                else
                {
                    originObjects.Add(go);
                }
            }

            if (sessionObjects.Count == 0)
            {
                Debug.LogWarning("[ARSessionBootstrapper] В Ar Objects нет объекта с ARSession.", this);
            }

            if (originObjects.Count == 0)
            {
                Debug.LogWarning("[ARSessionBootstrapper] В Ar Objects нет XR Origin.", this);
            }
        }

        private void RemoveTemporaryListener()
        {
            if (temporaryListener != null)
            {
                temporaryListener.enabled = false;
                Destroy(temporaryListener);
                temporaryListener = null;
            }
        }

        private void Log(string message)
        {
            if (logSteps)
            {
                Debug.Log($"[ARSessionBootstrapper] {message}", this);
            }
        }

        #endregion
    }
}
