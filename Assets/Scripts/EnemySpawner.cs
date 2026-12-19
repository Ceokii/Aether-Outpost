using System;
using System.Collections;
using System.Collections.Generic;
using AetherOutpost.Core;
using UnityEngine;
using UnityEngine.Events;

namespace AetherOutpost.Gameplay
{
    /// <summary>
    /// Спавнер врагов (Module 4.1 + параметры уровней Module 6.1).
    /// • Ровно 4 точки спавна на окружности поля вокруг центра Девайса: 0°, 90°, 180°, 270°
    ///   (0° = направление +Z GameplayRoot, т.е. в сторону игрока в момент установки Девайса).
    /// • Запрещено спавнить в той же точке два раза подряд (хранится индекс последнего спавна):
    ///   выбор равновероятен среди трёх оставшихся точек.
    /// • Интервал — случайный из диапазона уровня (L1: 10–15 с, L2: 8–12 с, L3: 6–9 с).
    /// • Тип — по ростеру уровня; первый враг любого уровня всегда Normal; на ур. 2–3 не больше 2 одинаковых подряд;
    ///   последние 2 врага ур. 3 — всегда Spiral.
    /// • Без вспышки: враг сам «опускается на нити» за 1.0 с (EnemyBase); звук — SFX №8/9/10 из его префаба.
    /// • Считает фотографии (враги, уничтоженные вспышкой); при X == n — все враги исчезают,
    ///   спавн останавливается, вызывается TargetReached (далее — победа, Module 6.2).
    /// • При уничтожении Девайса — все враги улетают вверх, спавн останавливается.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class EnemySpawner : MonoBehaviour
    {
        public const int SpawnPointCount = 4;
        public const float SpawnPointAngleStep = 360f / SpawnPointCount;

        [Header("References")]
        [SerializeField] private ARPlacementManager placementManager;
        [SerializeField] private DeviceHealth deviceHealth;

        [Header("Enemy Prefabs")]
        [SerializeField] private NormalEnemy normalEnemyPrefab;
        [Tooltip("Type B — Tough (следующий этап). Пока не назначен, вместо него спавнится Normal.")]
        [SerializeField] private EnemyBase toughEnemyPrefab;
        [Tooltip("Type C — Spiral (следующий этап). Пока не назначен, вместо него спавнится Normal.")]
        [SerializeField] private EnemyBase spiralEnemyPrefab;

        [Header("Timing")]
        [Tooltip("true — первый враг появляется сразу после старта игры; false — после первого случайного интервала.")]
        [SerializeField] private bool spawnFirstEnemyImmediately;


        [Header("Debug")]
        [SerializeField] private bool logSpawns = true;

        [Header("Events")]
        [SerializeField] private UnityEvent onTargetReached = new UnityEvent();

        private readonly List<EnemyBase> activeEnemies = new List<EnemyBase>();
        private readonly List<EnemyBase> despawnBuffer = new List<EnemyBase>();

        private LevelDefinition level;
        private Transform arenaRoot;
        private Coroutine spawnRoutine;
        private int lastSpawnIndex = -1;
        private EnemyType lastSpawnedType = EnemyType.Normal;
        private int sameTypeStreak;
        private bool hasSpawnedFirstEnemy;
        private bool isRunning;
        private int photosTaken;
        private int spawnCount;

        /// <summary>(сделано фото X, требуется n) — для UI «X/n».</summary>
        public event Action<int, int> PhotosChanged;

        /// <summary>X == n: все враги исчезли, спавн остановлен.</summary>
        public event Action TargetReached;

        public event Action<EnemyBase> EnemySpawned;

        public int PhotosTaken => photosTaken;
        public int TargetPhotos => level != null ? level.TargetPhotos : 0;
        public bool IsRunning => isRunning;
        public IReadOnlyList<EnemyBase> ActiveEnemies => activeEnemies;

        #region Lifecycle

        private void OnEnable()
        {
            if (placementManager != null)
            {
                placementManager.GameplayStarted += OnGameplayStarted;
            }

            if (deviceHealth != null)
            {
                deviceHealth.DeviceDestroyed += OnDeviceDestroyed;
            }
        }

        private void OnDisable()
        {
            if (placementManager != null)
            {
                placementManager.GameplayStarted -= OnGameplayStarted;
            }

            if (deviceHealth != null)
            {
                deviceHealth.DeviceDestroyed -= OnDeviceDestroyed;
            }

            StopSpawning();
        }

        private void Start()
        {
            if (placementManager == null)
            {
                Debug.LogError("[EnemySpawner] Не назначен ARPlacementManager.", this);
            }

            if (deviceHealth == null)
            {
                Debug.LogError("[EnemySpawner] Не назначен DeviceHealth.", this);
            }

            if (normalEnemyPrefab == null)
            {
                Debug.LogError("[EnemySpawner] Не назначен префаб NormalEnemy.", this);
            }
        }

        #endregion

        #region Start / Stop

        private void OnGameplayStarted()
        {
            level = placementManager.ActiveLevel;
            arenaRoot = placementManager.GameplayRoot;

            if (level == null || arenaRoot == null)
            {
                Debug.LogError("[EnemySpawner] Нет данных уровня или GameplayRoot — спавн невозможен.", this);
                return;
            }

            photosTaken = 0;
            spawnCount = 0;
            lastSpawnIndex = -1;
            hasSpawnedFirstEnemy = false;
            sameTypeStreak = 0;
            PhotosChanged?.Invoke(photosTaken, level.TargetPhotos);

            if (logSpawns)
            {
                Debug.Log($"[EnemySpawner] Старт уровня {level.LevelNumber}: n = {level.TargetPhotos}, " +
                          $"интервал {level.MinSpawnInterval}–{level.MaxSpawnInterval} с, " +
                          $"ростер N/T/S = {level.NormalChancePercent}/{level.ToughChancePercent}/{level.SpiralChancePercent}%.", this);
            }

            isRunning = true;
            spawnRoutine = StartCoroutine(SpawnLoop());
        }

        public void StopSpawning()
        {
            isRunning = false;

            if (spawnRoutine != null)
            {
                StopCoroutine(spawnRoutine);
                spawnRoutine = null;
            }
        }

        private void OnDeviceDestroyed()
        {
            StopSpawning();

            // Поражение: ВСЕ враги улетают вверх (как при атаке).
            DespawnAll(true);
        }

        /// <summary>
        /// Удалить всех врагов на сцене. withEffects — каждый улетает вверх (1.0 с), иначе исчезает мгновенно.
        /// </summary>
        public void DespawnAll(bool withEffects)
        {
            despawnBuffer.Clear();
            despawnBuffer.AddRange(activeEnemies);

            for (int i = 0; i < despawnBuffer.Count; i++)
            {
                if (despawnBuffer[i] != null)
                {
                    despawnBuffer[i].Despawn(withEffects);
                }
            }

            despawnBuffer.Clear();
            activeEnemies.Clear();
        }

        #endregion

        #region Spawn Loop

        private IEnumerator SpawnLoop()
        {
            if (spawnFirstEnemyImmediately)
            {
                SpawnNext();
            }

            while (isRunning)
            {
                float interval = level.GetRandomSpawnInterval();
                float elapsed = 0f;

                // Масштабируемое время: пауза (Time.timeScale = 0) замораживает таймер.
                while (elapsed < interval)
                {
                    yield return null;
                    elapsed += Time.deltaTime;
                }

                if (!isRunning || !CanSpawn())
                {
                    continue;
                }

                SpawnNext();
            }

            spawnRoutine = null;
        }

        private bool CanSpawn()
        {
            if (arenaRoot == null || (deviceHealth != null && deviceHealth.IsDestroyed))
            {
                return false;
            }

            GameManager gm = GameManager.Instance;
            return gm == null || gm.CurrentState == GameState.Playing;
        }

        private void SpawnNext()
        {
            EnemyType type = ChooseEnemyType(out string reason);
            EnemyBase prefab = ResolvePrefab(ref type);

            if (prefab == null)
            {
                Debug.LogError("[EnemySpawner] Нет префаба для спавна.", this);
                return;
            }

            int spawnIndex = PickSpawnIndex();
            float angle = spawnIndex * SpawnPointAngleStep;

            EnemyBase enemy = Instantiate(prefab, arenaRoot);
            enemy.name = $"{type}Enemy_{spawnCount + 1:00}_P{spawnIndex}";
            enemy.Photographed += OnEnemyPhotographed;
            enemy.Removed += OnEnemyRemoved;
            activeEnemies.Add(enemy);

            enemy.Initialize(new EnemySpawnContext(arenaRoot, spawnIndex, angle, deviceHealth, placementManager.Field));

            lastSpawnIndex = spawnIndex;
            sameTypeStreak = hasSpawnedFirstEnemy && type == lastSpawnedType ? sameTypeStreak + 1 : 1;
            lastSpawnedType = type;
            hasSpawnedFirstEnemy = true;
            spawnCount++;

            if (logSpawns)
            {
                Debug.Log($"[EnemySpawner] #{spawnCount}: {type} в точке {spawnIndex} ({angle:0}°){reason}, подряд: {sameTypeStreak}.", this);
            }

            EnemySpawned?.Invoke(enemy);
        }

        /// <summary>
        /// Выбор типа врага:
        ///  1) первый враг уровня — всегда Normal;
        ///  2) последние врагов уровня (FinalSpiralEnemies, ур. 3 — 2) — всегда Spiral. «Последний» = тот,
        ///     чьё фото было бы одним из двух последних нужных: сделано фото + живые враги ≥ n − 2;
        ///     на них ограничение «подряд» не действует;
        ///  3) иначе бросок по ростеру, но не больше MaxSameTypeInRow (ур. 2–3 — 2) одинаковых подряд.
        /// </summary>
        private EnemyType ChooseEnemyType(out string reason)
        {
            reason = string.Empty;

            if (!hasSpawnedFirstEnemy)
            {
                reason = " (первый — всегда Normal)";
                return EnemyType.Normal;
            }

            int finalSpirals = level.FinalSpiralEnemies;
            if (finalSpirals > 0 && photosTaken + activeEnemies.Count >= level.TargetPhotos - finalSpirals)
            {
                reason = $" (один из последних {finalSpirals} — всегда Spiral)";
                return EnemyType.Spiral;
            }

            EnemyType type = level.RollEnemyType(false);

            int maxInRow = level.MaxSameTypeInRow;
            if (maxInRow > 0 && type == lastSpawnedType && sameTypeStreak >= maxInRow)
            {
                EnemyType replacement = level.RollEnemyTypeExcluding(lastSpawnedType);
                if (replacement != type)
                {
                    reason = $" (замена: {type} уже {sameTypeStreak} раза подряд)";
                    type = replacement;
                }
            }

            return type;
        }

        /// <summary>
        /// Случайная точка из 4, но не та же, что в прошлый раз: равновероятно среди оставшихся 3.
        /// </summary>
        private int PickSpawnIndex()
        {
            if (lastSpawnIndex < 0)
            {
                return UnityEngine.Random.Range(0, SpawnPointCount);
            }

            int index = UnityEngine.Random.Range(0, SpawnPointCount - 1);
            if (index >= lastSpawnIndex)
            {
                index++;
            }

            return index;
        }

        private EnemyBase ResolvePrefab(ref EnemyType type)
        {
            switch (type)
            {
                case EnemyType.Tough when toughEnemyPrefab != null:
                    return toughEnemyPrefab;
                case EnemyType.Spiral when spiralEnemyPrefab != null:
                    return spiralEnemyPrefab;
                case EnemyType.Tough:
                case EnemyType.Spiral:
                    Debug.LogWarning($"[EnemySpawner] Префаб {type} не назначен — спавнится Normal.", this);
                    type = EnemyType.Normal;
                    return normalEnemyPrefab;
                default:
                    return normalEnemyPrefab;
            }
        }

        #endregion

        #region Enemy Callbacks

        private void OnEnemyPhotographed(EnemyBase enemy)
        {
            if (level == null || photosTaken >= level.TargetPhotos)
            {
                return;
            }

            photosTaken++;
            PhotosChanged?.Invoke(photosTaken, level.TargetPhotos);

            if (logSpawns)
            {
                Debug.Log($"[EnemySpawner] Фото {photosTaken}/{level.TargetPhotos}.", this);
            }

            if (photosTaken >= level.TargetPhotos)
            {
                StopSpawning();

                // Module 6.2: все остальные враги мгновенно погибают/исчезают сами.
                activeEnemies.Remove(enemy);
                DespawnAll(true);

                TargetReached?.Invoke();
                onTargetReached.Invoke();
            }
        }

        private void OnEnemyRemoved(EnemyBase enemy)
        {
            enemy.Photographed -= OnEnemyPhotographed;
            enemy.Removed -= OnEnemyRemoved;
            activeEnemies.Remove(enemy);
        }

        #endregion
    }
}
