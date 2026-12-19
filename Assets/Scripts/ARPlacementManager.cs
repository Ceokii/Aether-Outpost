using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using AetherOutpost.Core;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;

namespace AetherOutpost.Gameplay
{
    /// <summary>
    /// Module 2 + Module 3.1–3.3:
    /// 1) Луч из центра экрана по AR-плоскостям, прицел и индикатор точки на полу.
    /// 2) Кнопка «Выбрать Позицию» → «Проверка рельефа» → проверка свободного круга.
    /// 3) Ошибка: «Данная поверхность не подходит» 3.0 с → «Установите Девайс», кнопка снова активна.
    /// 4) Успех: «Установка девайса», спавн Девайса (высота 1.5 м, CapsuleCollider r = 0.5 м),
    ///    5-секундная сборка (анимация Activate + SFX), затем поле разрастается за 2.0 с, модель → Idle.
    /// 5) 5 сюжетных реплик по 2.0 с каждая → прицел возвращается → GameState.Playing.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class ARPlacementManager : MonoBehaviour
    {
        #region Constants (ТЗ)

        public const float DeviceHeight = 1.5f;
        public const float DeviceCapsuleRadius = 0.5f;
        public const float FailureMessageDuration = 3.0f;
        /// <summary>Время установки Девайса. Изменено по решению заказчика: 5.0 с (было 10.0 с по исходному ТЗ).</summary>
        public const float InitializationDuration = 5.0f;
        public const float NarrativeLineDuration = 2.0f;

        /// <summary>Разрастание поля из центра после сборки Девайса (не задерживает реплики).</summary>
        public const float FieldGrowDuration = 2.0f;

        public const string DefaultTaskInstallDevice = "Установите Девайс";
        public const string DefaultTaskCheckingTerrain = "Проверка рельефа";
        public const string DefaultTaskInstallingDevice = "Установка девайса";
        public const string DefaultMessageSurfaceUnsuitable = "Отклонено,\nнужна плоская окружность радиусом {0:0.##} метра.";
        public const string DefaultLevelLabelFormat = "Уровень {0}";

        #endregion

        private enum PlacementPhase
        {
            WaitingForSession,
            Scanning,
            Validating,
            ShowingFailure,
            Installing,
            Narrative,
            Completed
        }

        [Header("AR Foundation")]
        [SerializeField] private ARRaycastManager raycastManager;
        [SerializeField] private ARPlaneManager planeManager;
        [Tooltip("Необязательно. Если задан, корень игрового поля крепится к ARAnchor для стабильности.")]
        [SerializeField] private ARAnchorManager anchorManager;
        [Tooltip("Main Camera внутри XR Origin. Если пусто — Camera.main.")]
        [SerializeField] private Camera arCamera;
        [Tooltip("Запуск AR после загрузки сцены. Пока AR не готов, поиск пола не начинается.")]
        [SerializeField] private ARSessionBootstrapper sessionBootstrapper;

        [Header("UI")]
        [SerializeField] private ARHudController hud;

        [Header("Тексты (редактируются здесь, в инспекторе)")]
        [SerializeField] private string taskInstallDevice = DefaultTaskInstallDevice;
        [SerializeField] private string taskCheckingTerrain = DefaultTaskCheckingTerrain;
        [SerializeField] private string taskInstallingDevice = DefaultTaskInstallingDevice;
        [Tooltip("{0:0.##} — выбранный радиус защитного поля в метрах.")]
        [SerializeField, TextArea(1, 4)] private string messageSurfaceUnsuitable = DefaultMessageSurfaceUnsuitable;
        [Tooltip("{0} — номер уровня.")]
        [SerializeField] private string levelLabelFormat = DefaultLevelLabelFormat;
        [Tooltip("Сюжетные реплики после установки Девайса (каждая — 2.0 с). В последней строке {0} — число фотографий уровня.")]
        [SerializeField, TextArea(1, 4)] private string[] narrativeLines =
        {
            "Оно привлекает их",
            "Не дай им подобраться слишком близко",
            "Они реагируют на вспышку",
            "Следи за батареей",
            "Сделай {0} фотографий, чтобы завершить расследование"
        };

        [Header("Placement Indicator (необязательно)")]
        [Tooltip("3D-индикатор точки на полу, следует за попаданием луча.")]
        [SerializeField] private Transform placementIndicator;

        [Header("Device")]
        [Tooltip("Префаб Девайса. Pivot — у основания. Высота модели 1.5 м.")]
        [SerializeField] private GameObject devicePrefab;
        [Tooltip("Префаб поля (купол и кольцо) с компонентом DeviceFieldVisual.")]
        [SerializeField] private DeviceFieldVisual deviceFieldPrefab;
        [SerializeField] private Color deviceFieldInitialColor = Color.green;
        [Tooltip("Вспышка в момент появления Девайса (чтобы он не возникал «из воздуха»).")]
        [SerializeField] private WeakFlashSettings deviceSpawnFlash = new WeakFlashSettings
        {
            prefabOverride = null,
            color = new Color(0.8f, 1f, 0.85f, 1f),
            lightIntensity = 5f,
            lightRange = 3.5f,
            duration = 0.5f,
            glowRadius = 1.0f,
            glowMaterial = null
        };

        [Header("Device Activation (5 с)")]
        [Tooltip("Анимацией модели управляет DeviceController на корне префаба (Activate → Idle). " +
                 "Процедурная greybox-анимация (подъём + вращение), если у Девайса нет Animator с контроллером.")]
        [SerializeField] private bool useProceduralAnimationFallback = true;
        [Tooltip("Greybox: часть 5 с, за которую Девайс «вырастает» из пола.")]
        [SerializeField, Range(0.1f, InitializationDuration)] private float deviceRiseDuration = 3f;
        [Tooltip("Greybox: скорость вращения после подъёма (градусов в секунду).")]
        [SerializeField] private float deviceSpinSpeed = 45f;

        [Header("Validation")]
        [Tooltip("Сколько секунд показывать «Проверка рельефа» перед результатом. Не задано ТЗ — чисто для читаемости UI.")]
        [SerializeField, Min(0f)] private float validationDisplayDuration = 1f;
        [Tooltip("Объект выше пола на столько метров считается препятствием.")]
        [SerializeField, Min(0.01f)] private float obstacleMinHeight = 0.1f;
        [Tooltip("Объекты выше этой высоты над полом не мешают (люстры, потолок).")]
        [SerializeField, Min(0.1f)] private float obstacleMaxHeight = 2.0f;
        [Tooltip("Слои физических коллайдеров, считающихся препятствиями. По умолчанию Nothing.")]
        [SerializeField] private LayerMask physicsObstacleMask = 0;

        [Header("Anchoring")]
        [Tooltip("Крепить GameplayRoot к ARAnchor (стабильность на телефоне). Якорь корректно удаляется перед сменой сцены.")]
        [SerializeField] private bool anchorGameplayRoot = true;

        [Header("After Placement")]
        [Tooltip("Скрыть визуализацию AR-плоскостей и остановить их поиск после установки.")]
        [SerializeField] private bool hidePlanesAfterPlacement = true;

        [Header("Editor Fallback")]
        [Tooltip("Уровень для запуска сцены напрямую без GameManager из Главного Меню.")]
        [SerializeField, Range(1, 3)] private int fallbackLevelNumber = 1;

        [Header("Events")]
        [SerializeField] private UnityEvent onDeviceSpawned = new UnityEvent();
        [SerializeField] private UnityEvent onGameplayStarted = new UnityEvent();

        private readonly List<ARRaycastHit> raycastHits = new List<ARRaycastHit>();

        private PlacementPhase phase = PlacementPhase.Scanning;
        private bool hasCurrentHit;
        private Pose currentHitPose;
        private ARPlane currentHitPlane;
        private LevelDefinition activeLevel;
        private Transform gameplayRoot;
        private GameObject deviceInstance;
        private DeviceFieldVisual deviceFieldInstance;
        private DeviceController deviceController;

        /// <summary>Девайс заспавнен: (корень игрового поля, Девайс, поле).</summary>
        public event Action<Transform, GameObject, DeviceFieldVisual> DeviceSpawned;

        /// <summary>Установка и сюжетные реплики завершены, игра перешла в Playing.</summary>
        public event Action GameplayStarted;

        /// <summary>Результат каждой проверки поверхности (для отладки / аналитики).</summary>
        public event Action<SurfaceValidationResult> SurfaceValidated;

        public Transform GameplayRoot => gameplayRoot;
        public GameObject DeviceInstance => deviceInstance;
        public DeviceFieldVisual DeviceField => deviceFieldInstance;
        public DeviceController DeviceController => deviceController;
        public Vector3 DeviceCenter => gameplayRoot != null ? gameplayRoot.position : Vector3.zero;
        public LevelDefinition ActiveLevel => activeLevel;
        public FieldGeometry Field { get; private set; }
        public bool IsGameplayStarted => phase == PlacementPhase.Completed;

        #region Unity Lifecycle

        private void Awake()
        {
            Field = SettingsManager.LoadFieldGeometry();

            if (arCamera == null)
            {
                arCamera = Camera.main;
            }
        }

        private void OnEnable()
        {
            if (hud != null && hud.PlacePositionButton != null)
            {
                hud.PlacePositionButton.onClick.AddListener(OnPlacePositionPressed);
            }
        }

        private void OnDisable()
        {
            if (hud != null && hud.PlacePositionButton != null)
            {
                hud.PlacePositionButton.onClick.RemoveListener(OnPlacePositionPressed);
            }
        }

        private void Start()
        {
            activeLevel = ResolveActiveLevel();

            if (raycastManager == null || planeManager == null)
            {
                Debug.LogError("[ARPlacementManager] Не назначены ARRaycastManager / ARPlaneManager (компоненты на XR Origin).", this);
            }

            if (hud == null)
            {
                Debug.LogError("[ARPlacementManager] Не назначен ARHudController.", this);
                enabled = false;
                return;
            }

            GameManager gm = GameManager.Instance;
            if (gm != null && gm.CurrentState != GameState.ARPlacement && gm.CurrentState != GameState.Loading)
            {
                gm.SetState(GameState.ARPlacement);
            }

            hud.SetLevelText(SafeFormat(levelLabelFormat, activeLevel.LevelNumber));

            if (sessionBootstrapper != null && !sessionBootstrapper.IsReady)
            {
                // AR ещё перезапускается — ждём, иначе ARRaycastManager не инициализирован.
                phase = PlacementPhase.WaitingForSession;
                hud.SetTaskText(taskInstallDevice);
                hud.SetPlacementButtonVisible(false, true);
                hud.SetReticleVisible(false);
                sessionBootstrapper.Ready += OnSessionReady;
            }
            else
            {
                EnterScanningPhase();
            }
        }

        private void OnSessionReady()
        {
            sessionBootstrapper.Ready -= OnSessionReady;

            if (arCamera == null)
            {
                arCamera = Camera.main;
            }

            if (phase == PlacementPhase.WaitingForSession)
            {
                EnterScanningPhase();
            }
        }

        private void OnDestroy()
        {
            if (sessionBootstrapper != null)
            {
                sessionBootstrapper.Ready -= OnSessionReady;
            }
        }

        private void Update()
        {
            if (phase == PlacementPhase.Scanning
                || phase == PlacementPhase.Validating
                || phase == PlacementPhase.ShowingFailure)
            {
                UpdatePlacementRaycast();
            }
        }

        #endregion

        #region Scanning (Module 2.2 — прицел следует за AR Raycast)

        private void EnterScanningPhase()
        {
            phase = PlacementPhase.Scanning;

            hud.HideCenterMessage();
            hud.HideNarrative();
            hud.SetTaskText(taskInstallDevice);
            hud.SetReticleVisible(true);
            hud.ResetReticleColor();
            hud.SetPlacementButtonVisible(true);
            hud.SetPlacementButtonInteractable(true);
        }

        private void UpdatePlacementRaycast()
        {
            hasCurrentHit = false;
            currentHitPlane = null;

            if (raycastManager != null)
            {
                var screenCenter = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);

                if (raycastManager.Raycast(screenCenter, raycastHits, TrackableType.PlaneWithinPolygon))
                {
                    // Хиты отсортированы по расстоянию. Берём ближайшую горизонтальную плоскость «пол»,
                    // иначе — ближайшую любую (проверка всё равно её отклонит).
                    int chosenIndex = 0;
                    for (int i = 0; i < raycastHits.Count; i++)
                    {
                        ARPlane candidate = ResolvePlane(raycastHits[i]);
                        if (candidate != null && candidate.alignment == PlaneAlignment.HorizontalUp)
                        {
                            chosenIndex = i;
                            break;
                        }
                    }

                    ARRaycastHit hit = raycastHits[chosenIndex];
                    currentHitPose = hit.pose;
                    currentHitPlane = ResolvePlane(hit);
                    hasCurrentHit = true;
                }
            }

            if (placementIndicator != null)
            {
                bool showIndicator = hasCurrentHit && phase == PlacementPhase.Scanning;
                if (placementIndicator.gameObject.activeSelf != showIndicator)
                {
                    placementIndicator.gameObject.SetActive(showIndicator);
                }

                if (showIndicator)
                {
                    placementIndicator.SetPositionAndRotation(currentHitPose.position,
                        Quaternion.LookRotation(GetFlatDirectionToCamera(currentHitPose.position), Vector3.up));
                }
            }

            hud.SetScanningHintVisible(phase == PlacementPhase.Scanning && !hasCurrentHit);
        }

        private ARPlane ResolvePlane(ARRaycastHit hit)
        {
            ARPlane plane = hit.trackable as ARPlane;
            if (plane == null && planeManager != null)
            {
                plane = planeManager.GetPlane(hit.trackableId);
            }

            // Если плоскость была поглощена другой (слияние), проверяем итоговую.
            int guard = 0;
            while (plane != null && plane.subsumedBy != null && guard < 16)
            {
                plane = plane.subsumedBy;
                guard++;
            }

            return plane;
        }

        #endregion

        #region Validation (Module 2.2 — проверка свободного круга)

        private void OnPlacePositionPressed()
        {
            if (phase != PlacementPhase.Scanning)
            {
                return;
            }

            GameManager gm = GameManager.Instance;
            if (gm != null && gm.IsPaused)
            {
                return;
            }

            bool snapshotHasHit = hasCurrentHit;
            Pose snapshotPose = currentHitPose;
            ARPlane snapshotPlane = currentHitPlane;

            phase = PlacementPhase.Validating;
            hud.SetTaskText(taskCheckingTerrain);
            hud.SetPlacementButtonInteractable(false);
            hud.SetScanningHintVisible(false);

            StartCoroutine(ValidationRoutine(snapshotHasHit, snapshotPose, snapshotPlane));
        }

        private IEnumerator ValidationRoutine(bool snapshotHasHit, Pose snapshotPose, ARPlane snapshotPlane)
        {
            if (validationDisplayDuration > 0f)
            {
                yield return new WaitForSeconds(validationDisplayDuration);
            }

            SurfaceValidationResult result = snapshotHasHit
                ? PlaneAreaValidator.Validate(
                    snapshotPlane,
                    snapshotPose.position,
                    Field.Radius,
                    planeManager,
                    obstacleMinHeight,
                    obstacleMaxHeight,
                    physicsObstacleMask)
                : SurfaceValidationResult.Fail(SurfaceValidationStatus.NoPlaneHit, 0f);

            SurfaceValidated?.Invoke(result);

            if (result.IsValid)
            {
                BeginInstallation(snapshotPose);
            }
            else
            {
                Debug.Log($"[ARPlacementManager] Поверхность отклонена: {result.Status}, запас = {result.EdgeClearance:F2} м.", this);
                yield return FailureRoutine();
            }
        }

        private IEnumerator FailureRoutine()
        {
            phase = PlacementPhase.ShowingFailure;
            hud.ShowCenterMessage(SafeFormat(messageSurfaceUnsuitable, Field.Radius));

            yield return new WaitForSeconds(FailureMessageDuration);

            hud.HideCenterMessage();
            hud.SetTaskText(taskInstallDevice);
            hud.SetPlacementButtonInteractable(true);
            phase = PlacementPhase.Scanning;
        }

        #endregion

        #region Installation (Module 3.1)

        private void BeginInstallation(Pose pose)
        {
            phase = PlacementPhase.Installing;

            GameManager gm = GameManager.Instance;
            if (gm != null)
            {
                gm.SetState(GameState.DeviceInitialization);
            }

            hud.SetTaskText(taskInstallingDevice);
            hud.SetPlacementButtonVisible(false);
            hud.SetReticleVisible(false);
            hud.SetScanningHintVisible(false);

            if (placementIndicator != null)
            {
                placementIndicator.gameObject.SetActive(false);
            }

            if (hidePlanesAfterPlacement)
            {
                HidePlanes();
            }

            SpawnDevice(pose);
            StartCoroutine(InstallationSequence());
        }

        private void SpawnDevice(Pose pose)
        {
            Quaternion facingCamera = Quaternion.LookRotation(GetFlatDirectionToCamera(pose.position), Vector3.up);

            var rootObject = new GameObject("GameplayRoot");
            gameplayRoot = rootObject.transform;
            gameplayRoot.SetPositionAndRotation(pose.position, facingCamera);

            if (anchorGameplayRoot && anchorManager != null)
            {
                rootObject.AddComponent<ARAnchor>();
            }

            if (devicePrefab != null)
            {
                deviceInstance = Instantiate(devicePrefab, gameplayRoot);
            }
            else
            {
                deviceInstance = CreateGreyboxDevice();
                deviceInstance.transform.SetParent(gameplayRoot, false);
            }

            deviceInstance.name = "Device";
            deviceInstance.transform.localPosition = Vector3.zero;
            deviceInstance.transform.localRotation = Quaternion.identity;

            // Модель: выравнивание по полу и центру поля + управление анимацией.
            deviceController = deviceInstance.GetComponent<DeviceController>();
            if (deviceController == null)
            {
                deviceController = deviceInstance.AddComponent<DeviceController>();
            }

            // Сужаем весь префаб до выравнивания, не меняя AR-якорь или дочерние клипы.
            Transform model = deviceInstance.transform;
            model.localScale = Vector3.Scale(model.localScale, Field.HorizontalScale);
            deviceController.PrepareAndAlign();

            // Хитбокс — отдельный объект строго в центре поля, не зависит от смещений и анимации модели.
            CreateDeviceHitbox(gameplayRoot);

            // Вспышка появления Девайса (на середине его высоты).
            deviceSpawnFlash.Spawn(gameplayRoot.TransformPoint(new Vector3(0f, DeviceHeight * 0.5f, 0f)));

            if (deviceFieldPrefab != null)
            {
                deviceFieldInstance = Instantiate(deviceFieldPrefab, gameplayRoot);
            }
            else
            {
                var fieldObject = new GameObject("DeviceField");
                fieldObject.transform.SetParent(gameplayRoot, false);
                deviceFieldInstance = fieldObject.AddComponent<DeviceFieldVisual>();
            }

            deviceFieldInstance.name = "DeviceField";
            deviceFieldInstance.transform.localPosition = Vector3.zero;
            deviceFieldInstance.transform.localRotation = Quaternion.identity;
            deviceFieldInstance.SetColor(deviceFieldInitialColor);

            // Поле появится только после 5-секундной сборки Девайса (разрастание из центра за 2.0 с).
            deviceFieldInstance.PrepareHidden(Field);

            DeviceSpawned?.Invoke(gameplayRoot, deviceInstance, deviceFieldInstance);
            onDeviceSpawned.Invoke();
        }

        /// <summary>
        /// CapsuleCollider Девайса: radius = 0.5 м, height = 1.5 м, ось Y, основание — центр поля на полу.
        /// </summary>
        private static void CreateDeviceHitbox(Transform root)
        {
            var hitboxObject = new GameObject("DeviceHitbox");
            hitboxObject.transform.SetParent(root, false);
            hitboxObject.transform.localPosition = Vector3.zero;
            hitboxObject.transform.localRotation = Quaternion.identity;
            hitboxObject.transform.localScale = Vector3.one;

            var capsule = hitboxObject.AddComponent<CapsuleCollider>();
            capsule.direction = 1;
            capsule.radius = DeviceCapsuleRadius;
            capsule.height = DeviceHeight;
            capsule.center = new Vector3(0f, DeviceHeight * 0.5f, 0f);
            capsule.isTrigger = false;
        }

        /// <summary>
        /// Greybox-Девайс из примитивов, если префаб не назначен: узкая антенна высотой 1.5 м.
        /// </summary>
        private static GameObject CreateGreyboxDevice()
        {
            var root = new GameObject("Device");

            GameObject baseBlock = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            baseBlock.name = "Base";
            UnityEngine.Object.Destroy(baseBlock.GetComponent<Collider>());
            baseBlock.transform.SetParent(root.transform, false);
            baseBlock.transform.localScale = new Vector3(0.3f, 0.1f, 0.3f);
            baseBlock.transform.localPosition = new Vector3(0f, 0.1f, 0f);

            GameObject mast = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            mast.name = "Antenna";
            UnityEngine.Object.Destroy(mast.GetComponent<Collider>());
            mast.transform.SetParent(root.transform, false);
            mast.transform.localScale = new Vector3(0.06f, 0.6f, 0.06f);
            mast.transform.localPosition = new Vector3(0f, 0.8f, 0f);

            GameObject tip = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            tip.name = "Tip";
            UnityEngine.Object.Destroy(tip.GetComponent<Collider>());
            tip.transform.SetParent(root.transform, false);
            tip.transform.localScale = new Vector3(0.1f, 0.1f, 0.1f);
            tip.transform.localPosition = new Vector3(0f, 1.45f, 0f);

            return root;
        }

        private IEnumerator InstallationSequence()
        {
            // --- Сборка Девайса ровно 5.0 с: анимация Activate (замедлена под 5 с) + звук установки ---
            // SFX №2 — звук установки из префаба Девайса.
            if (deviceController != null)
            {
                deviceController.PlayInstallSound();
            }

            if (deviceController != null && deviceController.HasAnimator)
            {
                // Внутри: Activate ровно 5.0 с → плавный переход в зацикленный Idle.
                yield return deviceController.PlayActivation(InitializationDuration);
            }
            else if (useProceduralAnimationFallback)
            {
                yield return PlayProceduralActivation();
            }
            else
            {
                yield return new WaitForSeconds(InitializationDuration);
            }

            // Greybox-путь (нет Animator): отмечаем переход в Idle.
            if (deviceController != null && !deviceController.IsIdle)
            {
                deviceController.EnterIdle();
            }

            // --- Девайс собран: SFX №3 (активация) + SFX №4 (loop поля) из префаба Девайса ---
            if (deviceController != null)
            {
                deviceController.OnInstallationComplete();
            }

            // --- Поле разрастается из центра за 2.0 с, параллельно с репликами ---
            if (deviceFieldInstance != null)
            {
                deviceFieldInstance.Grow(FieldGrowDuration);
            }

            // --- Сюжетные реплики, ровно 2.0 с каждая (Module 3.2) ---
            phase = PlacementPhase.Narrative;
            hud.SetTaskText(string.Empty);

            int targetPhotos = activeLevel.TargetPhotos;
            int lineCount = narrativeLines != null ? narrativeLines.Length : 0;
            for (int i = 0; i < lineCount; i++)
            {
                string line = SafeFormat(narrativeLines[i], targetPhotos);
                if (string.IsNullOrEmpty(line))
                {
                    continue;
                }

                hud.ShowNarrative(line);
                yield return new WaitForSeconds(NarrativeLineDuration);
            }

            // --- Активация основного игрового UI (Module 3.3) ---
            hud.HideNarrative();
            hud.ResetReticleColor();
            hud.SetReticleVisible(true);

            GameManager gm = GameManager.Instance;
            while (gm != null && gm.IsPaused)
            {
                yield return null;
            }

            phase = PlacementPhase.Completed;

            if (gm != null)
            {
                gm.SetState(GameState.Playing);
            }

            GameplayStarted?.Invoke();
            onGameplayStarted.Invoke();
        }

        #endregion

        /// <summary>
        /// Greybox-анимация, если у префаба нет Animator: подъём из пола + вращение, ровно 5.0 с.
        /// </summary>
        private IEnumerator PlayProceduralActivation()
        {
            Transform deviceTransform = deviceInstance.transform;
            Vector3 targetScale = deviceTransform.localScale;
            Quaternion startRotation = deviceTransform.localRotation;
            float riseDuration = Mathf.Min(deviceRiseDuration, InitializationDuration);
            float elapsed = 0f;

            deviceTransform.localScale = new Vector3(targetScale.x, 0f, targetScale.z);

            while (elapsed < InitializationDuration)
            {
                elapsed += Time.deltaTime;
                float clamped = Mathf.Min(elapsed, InitializationDuration);

                float riseT = Mathf.Clamp01(clamped / riseDuration);
                float easedRise = 1f - Mathf.Pow(1f - riseT, 3f);
                deviceTransform.localScale = new Vector3(targetScale.x, targetScale.y * easedRise, targetScale.z);

                if (clamped > riseDuration)
                {
                    float spinAngle = (clamped - riseDuration) * deviceSpinSpeed;
                    deviceTransform.localRotation = startRotation * Quaternion.Euler(0f, spinAngle, 0f);
                }

                yield return null;
            }

            deviceTransform.localScale = targetScale;
            deviceTransform.localRotation = startRotation;
        }

        #region Helpers

        private LevelDefinition ResolveActiveLevel()
        {
            GameManager gm = GameManager.Instance;
            if (gm != null && gm.CurrentLevel != null)
            {
                return gm.CurrentLevel;
            }

            LevelDefinition[] matrix = LevelDefinition.CreateDefaultMatrix();
            int index = Mathf.Clamp(fallbackLevelNumber - 1, 0, matrix.Length - 1);
            Debug.LogWarning($"[ARPlacementManager] GameManager не найден — используется уровень {index + 1} по умолчанию.", this);
            return matrix[index];
        }

        private Vector3 GetFlatDirectionToCamera(Vector3 fromPosition)
        {
            if (arCamera == null)
            {
                arCamera = Camera.main;
            }

            if (arCamera == null)
            {
                return Vector3.forward;
            }

            Vector3 direction = arCamera.transform.position - fromPosition;
            direction.y = 0f;

            return direction.sqrMagnitude > 0.0001f ? direction.normalized : Vector3.forward;
        }

        private void HidePlanes()
        {
            if (planeManager == null)
            {
                return;
            }

            foreach (ARPlane plane in planeManager.trackables)
            {
                plane.gameObject.SetActive(false);
            }

            planeManager.enabled = false;
        }

        #endregion

        /// <summary>
        /// string.Format, устойчивый к опечаткам в тексте из инспектора (например, лишней «{»).
        /// </summary>
        private static string SafeFormat(string format, object value)
        {
            if (string.IsNullOrEmpty(format))
            {
                return string.Empty;
            }

            try
            {
                return string.Format(CultureInfo.InvariantCulture, format, value);
            }
            catch (System.FormatException)
            {
                return format;
            }
        }
    }

    #region Validation Types

    public enum SurfaceValidationStatus
    {
        Valid,
        NoPlaneHit,
        PlaneNotTracking,
        PlaneNotHorizontal,
        PlaneHasNoBoundary,
        PointOutsidePlane,
        InsufficientArea,
        ObstructedByPlane,
        ObstructedByCollider
    }

    public readonly struct SurfaceValidationResult
    {
        public readonly SurfaceValidationStatus Status;

        /// <summary>Расстояние от точки до ближайшего края плоскости (м).</summary>
        public readonly float EdgeClearance;

        public bool IsValid => Status == SurfaceValidationStatus.Valid;

        private SurfaceValidationResult(SurfaceValidationStatus status, float edgeClearance)
        {
            Status = status;
            EdgeClearance = edgeClearance;
        }

        public static SurfaceValidationResult Success(float edgeClearance)
        {
            return new SurfaceValidationResult(SurfaceValidationStatus.Valid, edgeClearance);
        }

        public static SurfaceValidationResult Fail(SurfaceValidationStatus status, float edgeClearance)
        {
            return new SurfaceValidationResult(status, edgeClearance);
        }
    }

    /// <summary>
    /// Вокруг точки установки должен помещаться свободный круг выбранного радиуса.
    /// </summary>
    public static class PlaneAreaValidator
    {
        private const float Epsilon = 0.0001f;
        private static readonly List<Vector3> WorldPolygonBuffer = new List<Vector3>(64);
        private static readonly Collider[] ColliderBuffer = new Collider[32];

        public static SurfaceValidationResult Validate(
            ARPlane plane,
            Vector3 worldPoint,
            float radius,
            ARPlaneManager planeManager,
            float obstacleMinHeight,
            float obstacleMaxHeight,
            LayerMask physicsObstacleMask)
        {
            // 1. Плоскость существует и отслеживается.
            if (plane == null)
            {
                return SurfaceValidationResult.Fail(SurfaceValidationStatus.NoPlaneHit, 0f);
            }

            if (plane.trackingState != TrackingState.Tracking)
            {
                return SurfaceValidationResult.Fail(SurfaceValidationStatus.PlaneNotTracking, 0f);
            }

            // 2. Ровная горизонтальная плоскость, смотрящая вверх (пол).
            if (plane.alignment != PlaneAlignment.HorizontalUp)
            {
                return SurfaceValidationResult.Fail(SurfaceValidationStatus.PlaneNotHorizontal, 0f);
            }

            NativeArray<Vector2> boundary = plane.boundary;
            if (!boundary.IsCreated || boundary.Length < 3)
            {
                return SurfaceValidationResult.Fail(SurfaceValidationStatus.PlaneHasNoBoundary, 0f);
            }

            // 3. Точка в пространстве плоскости: plane-space (x, y) == локальные (x, z).
            Vector3 local = plane.transform.InverseTransformPoint(worldPoint);
            var point = new Vector2(local.x, local.z);

            if (!IsPointInPolygon(point, boundary))
            {
                return SurfaceValidationResult.Fail(SurfaceValidationStatus.PointOutsidePlane, 0f);
            }

            // 4. Окружность поля целиком внутри границы: расстояние до каждого края >= радиуса.
            float clearance = DistanceToPolygonEdges(point, boundary);
            if (clearance + Epsilon < radius)
            {
                return SurfaceValidationResult.Fail(SurfaceValidationStatus.InsufficientArea, clearance);
            }

            // 5. Отсутствие препятствий: другие AR-плоскости (столы, стены, ящики) внутри выбранного радиуса.
            if (planeManager != null && IsObstructedByOtherPlanes(plane, worldPoint, radius, planeManager,
                    obstacleMinHeight, obstacleMaxHeight))
            {
                return SurfaceValidationResult.Fail(SurfaceValidationStatus.ObstructedByPlane, clearance);
            }

            // 6. Отсутствие препятствий среди физических коллайдеров выбранных слоёв.
            if (physicsObstacleMask.value != 0 && IsObstructedByColliders(worldPoint, radius,
                    obstacleMinHeight, obstacleMaxHeight, physicsObstacleMask))
            {
                return SurfaceValidationResult.Fail(SurfaceValidationStatus.ObstructedByCollider, clearance);
            }

            return SurfaceValidationResult.Success(clearance);
        }

        /// <summary>
        /// Точка внутри многоугольника (метод трассировки луча, even-odd).
        /// </summary>
        public static bool IsPointInPolygon(Vector2 point, NativeArray<Vector2> polygon)
        {
            bool inside = false;
            int count = polygon.Length;

            for (int i = 0, j = count - 1; i < count; j = i++)
            {
                Vector2 a = polygon[i];
                Vector2 b = polygon[j];

                bool crosses = (a.y > point.y) != (b.y > point.y);
                if (crosses)
                {
                    float xIntersection = (b.x - a.x) * (point.y - a.y) / (b.y - a.y) + a.x;
                    if (point.x < xIntersection)
                    {
                        inside = !inside;
                    }
                }
            }

            return inside;
        }

        /// <summary>
        /// Минимальное расстояние от точки до рёбер многоугольника.
        /// </summary>
        public static float DistanceToPolygonEdges(Vector2 point, NativeArray<Vector2> polygon)
        {
            float minDistance = float.MaxValue;
            int count = polygon.Length;

            for (int i = 0, j = count - 1; i < count; j = i++)
            {
                float distance = DistancePointToSegment(point, polygon[j], polygon[i]);
                if (distance < minDistance)
                {
                    minDistance = distance;
                }
            }

            return minDistance;
        }

        public static float DistancePointToSegment(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float lengthSquared = ab.sqrMagnitude;

            if (lengthSquared < Epsilon * Epsilon)
            {
                return Vector2.Distance(p, a);
            }

            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / lengthSquared);
            Vector2 projection = a + ab * t;
            return Vector2.Distance(p, projection);
        }

        private static bool IsObstructedByOtherPlanes(
            ARPlane floorPlane,
            Vector3 center,
            float radius,
            ARPlaneManager planeManager,
            float obstacleMinHeight,
            float obstacleMaxHeight)
        {
            float floorY = center.y;
            float bandMin = floorY + obstacleMinHeight;
            float bandMax = floorY + obstacleMaxHeight;
            var center2D = new Vector2(center.x, center.z);

            foreach (ARPlane other in planeManager.trackables)
            {
                if (other == null || other == floorPlane || other.subsumedBy != null)
                {
                    continue;
                }

                if (other.trackingState == TrackingState.None)
                {
                    continue;
                }

                NativeArray<Vector2> boundary = other.boundary;
                if (!boundary.IsCreated || boundary.Length < 2)
                {
                    continue;
                }

                WorldPolygonBuffer.Clear();
                float minY = float.MaxValue;
                float maxY = float.MinValue;

                for (int i = 0; i < boundary.Length; i++)
                {
                    Vector3 world = other.transform.TransformPoint(new Vector3(boundary[i].x, 0f, boundary[i].y));
                    WorldPolygonBuffer.Add(world);
                    minY = Mathf.Min(minY, world.y);
                    maxY = Mathf.Max(maxY, world.y);
                }

                // Плоскость целиком ниже порога препятствия или выше рабочей высоты — не мешает.
                if (maxY < bandMin || minY > bandMax)
                {
                    continue;
                }

                if (PolygonIntersectsCircleXZ(center2D, radius, WorldPolygonBuffer))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Пересекает ли проекция многоугольника на пол (XZ) круг: ребро ближе радиуса или центр внутри.
        /// </summary>
        private static bool PolygonIntersectsCircleXZ(Vector2 center, float radius, List<Vector3> polygon)
        {
            int count = polygon.Count;
            bool inside = false;

            for (int i = 0, j = count - 1; i < count; j = i++)
            {
                var a = new Vector2(polygon[i].x, polygon[i].z);
                var b = new Vector2(polygon[j].x, polygon[j].z);

                if (DistancePointToSegment(center, a, b) < radius - Epsilon)
                {
                    return true;
                }

                bool crosses = (a.y > center.y) != (b.y > center.y);
                if (crosses && Mathf.Abs(b.y - a.y) > Epsilon)
                {
                    float xIntersection = (b.x - a.x) * (center.y - a.y) / (b.y - a.y) + a.x;
                    if (center.x < xIntersection)
                    {
                        inside = !inside;
                    }
                }
            }

            return count >= 3 && inside;
        }

        private static bool IsObstructedByColliders(
            Vector3 center,
            float radius,
            float obstacleMinHeight,
            float obstacleMaxHeight,
            LayerMask mask)
        {
            float bandHeight = obstacleMaxHeight - obstacleMinHeight;
            var boxCenter = new Vector3(center.x, center.y + obstacleMinHeight + bandHeight * 0.5f, center.z);
            var halfExtents = new Vector3(radius, bandHeight * 0.5f, radius);

            int count = Physics.OverlapBoxNonAlloc(boxCenter, halfExtents, ColliderBuffer, Quaternion.identity,
                mask, QueryTriggerInteraction.Ignore);

            var center2D = new Vector2(center.x, center.z);

            for (int i = 0; i < count; i++)
            {
                Collider collider = ColliderBuffer[i];
                if (collider == null)
                {
                    continue;
                }

                // bounds.ClosestPoint работает для любых коллайдеров, включая невыпуклые MeshCollider.
                Vector3 closest = collider.bounds.ClosestPoint(new Vector3(center.x, boxCenter.y, center.z));
                if (Vector2.Distance(center2D, new Vector2(closest.x, closest.z)) < radius - Epsilon)
                {
                    return true;
                }
            }

            return false;
        }
    }

    #endregion
}
