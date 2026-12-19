using System;
using System.Collections;
using AetherOutpost.Core;
using UnityEngine;

namespace AetherOutpost.Gameplay
{
    /// <summary>
    /// Спавнер батареек (Module 5.2).
    /// • Стартует после установки Девайса и сюжетных реплик (ARPlacementManager.GameplayStarted).
    /// • Отдельный таймер, диапазон зависит от уровня (LevelDefinition): L1 10–20 с, L2 8–16 с, L3 6–12 с.
    /// • Спавн: 3D-батарейка в случайной точке ровно на окружности поля на полу + слабая вспышка.
    /// • На сцене одновременно не более 1 батарейки: таймер идёт только когда батарейки нет.
    /// • После подбора сразу запускается новый таймер (диапазон уровня).
    /// • Останавливается при победе (все фото сделаны) и при поражении.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class BatterySpawner : MonoBehaviour
    {
        /// <summary>Запасной диапазон, если уровень недоступен (значения уровня 1).</summary>
        public const float FallbackMinSpawnInterval = 10.0f;
        public const float FallbackMaxSpawnInterval = 20.0f;

        [Header("References")]
        [SerializeField] private ARPlacementManager placementManager;
        [SerializeField] private BatteryManager batteryManager;
        [SerializeField] private EnemySpawner enemySpawner;
        [Tooltip("Main Camera внутри XR Origin. Если пусто — Camera.main.")]
        [SerializeField] private Camera arCamera;

        [Header("Prefab")]
        [SerializeField] private BatteryItem batteryPrefab;

        [Header("Spawn Feedback (слабая вспышка, без звука)")]
        [SerializeField] private WeakFlashSettings spawnFlash = WeakFlashSettings.Default;

        [Header("Debug")]
        [SerializeField] private bool logSpawns = true;

        private Transform arenaRoot;
        private BatteryItem currentBattery;
        private Coroutine timerRoutine;
        private bool isRunning;
        private GameManager gameManager;

        public event Action<BatteryItem> BatterySpawned;
        public event Action BatteryCollected;

        public BatteryItem CurrentBattery => currentBattery;
        public bool IsRunning => isRunning;

        private void Awake()
        {
            if (arCamera == null)
            {
                arCamera = Camera.main;
            }
        }

        private void OnEnable()
        {
            if (placementManager != null) placementManager.GameplayStarted += OnGameplayStarted;
            if (enemySpawner != null) enemySpawner.TargetReached += OnTargetReached;
        }

        private void OnDisable()
        {
            if (placementManager != null) placementManager.GameplayStarted -= OnGameplayStarted;
            if (enemySpawner != null) enemySpawner.TargetReached -= OnTargetReached;
            if (gameManager != null) gameManager.StateChanged -= OnGameStateChanged;

            StopTimer();
        }

        private void Start()
        {
            gameManager = GameManager.Instance;
            if (gameManager != null)
            {
                gameManager.StateChanged += OnGameStateChanged;
            }

            if (placementManager == null || batteryManager == null || batteryPrefab == null)
            {
                Debug.LogError("[BatterySpawner] Не назначены PlacementManager / BatteryManager / Battery Prefab.", this);
            }
        }

        private void OnGameplayStarted()
        {
            arenaRoot = placementManager.GameplayRoot;
            if (arenaRoot == null)
            {
                Debug.LogError("[BatterySpawner] GameplayRoot отсутствует — спавн батареек невозможен.", this);
                return;
            }

            isRunning = true;
            StartTimer();
        }

        private void OnTargetReached()
        {
            Stop();
        }

        private void OnGameStateChanged(GameState previous, GameState current)
        {
            if (current == GameState.Victory || current == GameState.Defeat)
            {
                Stop();
            }
        }

        /// <summary>Полная остановка: таймер и текущая батарейка удаляются.</summary>
        public void Stop()
        {
            isRunning = false;
            StopTimer();

            if (currentBattery != null)
            {
                currentBattery.PickedUp -= OnBatteryPickedUp;
                currentBattery.Despawn();
                currentBattery = null;
            }
        }

        private void StartTimer()
        {
            StopTimer();

            if (isRunning && currentBattery == null)
            {
                timerRoutine = StartCoroutine(SpawnTimerRoutine());
            }
        }

        private void StopTimer()
        {
            if (timerRoutine != null)
            {
                StopCoroutine(timerRoutine);
                timerRoutine = null;
            }
        }

        private IEnumerator SpawnTimerRoutine()
        {
            LevelDefinition level = placementManager != null ? placementManager.ActiveLevel : null;
            float interval = level != null
                ? level.GetRandomBatterySpawnInterval()
                : UnityEngine.Random.Range(FallbackMinSpawnInterval, FallbackMaxSpawnInterval);
            float elapsed = 0f;

            if (logSpawns)
            {
                string range = level != null
                    ? $"{level.BatteryMinSpawnInterval}–{level.BatteryMaxSpawnInterval}"
                    : $"{FallbackMinSpawnInterval}–{FallbackMaxSpawnInterval}";
                Debug.Log($"[BatterySpawner] Следующая батарейка через {interval:F1} с (диапазон уровня {range} с).", this);
            }

            // Масштабируемое время: пауза замораживает таймер.
            while (elapsed < interval)
            {
                yield return null;
                elapsed += Time.deltaTime;
            }

            timerRoutine = null;

            if (!isRunning)
            {
                yield break;
            }

            // Если игра на паузе в момент срабатывания — ждём продолжения.
            while (gameManager != null && gameManager.IsPaused)
            {
                yield return null;
            }

            if (isRunning && (gameManager == null || gameManager.CurrentState == GameState.Playing))
            {
                SpawnBattery();
            }
        }

        private void SpawnBattery()
        {
            if (batteryPrefab == null || arenaRoot == null || currentBattery != null)
            {
                return;
            }

            // Случайная точка ровно на окружности поля (на полу, y = 0 в пространстве GameplayRoot).
            float angle = UnityEngine.Random.Range(0f, 360f);
            FieldGeometry field = placementManager.Field;
            Vector3 localPosition = EnemyBase.DirectionFromAngle(angle) * field.Radius;

            if (arCamera == null)
            {
                arCamera = Camera.main;
            }

            BatteryItem battery = Instantiate(batteryPrefab, arenaRoot);
            battery.name = "Battery";
            battery.transform.localPosition = localPosition;
            battery.transform.localRotation = Quaternion.LookRotation(-EnemyBase.DirectionFromAngle(angle), Vector3.up);
            battery.Initialize(batteryManager, arCamera, field);
            battery.PickedUp += OnBatteryPickedUp;
            currentBattery = battery;

            Vector3 worldPosition = battery.transform.position;
            spawnFlash.Spawn(worldPosition + Vector3.up * 0.15f);

            if (logSpawns)
            {
                Debug.Log($"[BatterySpawner] Батарейка на {angle:0}° (r = {field.Radius} м).", this);
            }

            BatterySpawned?.Invoke(battery);
        }

        private void OnBatteryPickedUp(BatteryItem battery)
        {
            battery.PickedUp -= OnBatteryPickedUp;

            if (currentBattery == battery)
            {
                currentBattery = null;
            }

            BatteryCollected?.Invoke();

            // Новый таймер 10–20 с запускается сразу после подбора.
            StartTimer();
        }
    }
}
