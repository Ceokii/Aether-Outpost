using System;
using System.Collections;
using AetherOutpost.Core;
using UnityEngine;

namespace AetherOutpost.Gameplay
{
    /// <summary>
    /// Данные, которые спавнер передаёт врагу при появлении.
    /// </summary>
    public readonly struct EnemySpawnContext
    {
        /// <summary>Корень игрового поля (GameplayRoot): центр Девайса = (0,0,0) в его локальных координатах.</summary>
        public readonly Transform ArenaRoot;
        public readonly int SpawnPointIndex;
        /// <summary>Угол точки спавна относительно центра Девайса: 0 / 90 / 180 / 270.</summary>
        public readonly float SpawnAngleDegrees;
        public readonly DeviceHealth Device;
        public readonly FieldGeometry Field;

        public EnemySpawnContext(Transform arenaRoot, int spawnPointIndex, float spawnAngleDegrees, DeviceHealth device,
            FieldGeometry field)
        {
            ArenaRoot = arenaRoot;
            SpawnPointIndex = spawnPointIndex;
            SpawnAngleDegrees = spawnAngleDegrees;
            Device = device;
            Field = field;
        }
    }

    /// <summary>
    /// Базовый класс врага (Module 4.2) — «призрак-картонка на нити».
    /// Хитбокс: CapsuleCollider высотой 2.0 м и радиусом 1.0 м.
    /// Путь от края поля до модели Девайса меняется пропорционально радиусу поля.
    ///
    /// Жизненный цикл:
    ///  1) Появление (ровно 1.0 с): враг «опускается на нити» с высоты Appear Height до нормального положения.
    ///     Хитбокс и звук опускаются вместе с ним. Вспышка не действует, к Девайсу не движется.
    ///  2) Приземлился → запускается анимация покачивания модели, начинается поведение типа (путь к Девайсу).
    ///     Итого время до атаки = 1.0 с + время типа.
    ///  3) Атака или уничтожение вспышкой → звук и покачивание останавливаются мгновенно,
    ///     враг «улетает вверх» на Disappear Height за 1.0 с (вспышка не действует) и удаляется.
    /// Модель всегда повёрнута к игроку ЛИЦОМ, только по горизонтали (без наклона вверх/вниз).
    /// Модели из Blender смотрят лицом в −Z Unity, поэтому по умолчанию добавляется разворот на 180° (Model Yaw Offset).
    /// Анимация модели накладывается ПОВЕРХ позы из префаба (Keep Prefab Pose): клип из FBX больше не стирает
    /// поворот/масштаб/сдвиг модели, заданные в префабе, — добавляется только само покачивание.
    /// При каждой вспышке, попавшей во врага, — слабая вспышка на нём.
    /// Все движения — в локальных координатах GameplayRoot; время масштабируемое (пауза всё замораживает).
    /// </summary>
    [DisallowMultipleComponent]
    public abstract class EnemyBase : MonoBehaviour
    {
        public const float HitboxHeight = 2.0f;
        public const float HitboxRadius = 1.0f;
        public float SpawnRadius { get; private set; }
        public float AttackRadius { get; private set; }
        public float ApproachDistance => SpawnRadius - AttackRadius;

        /// <summary>Длительность «спуска на нити» при появлении.</summary>
        public const float AppearDuration = 1.0f;

        /// <summary>Длительность «улёта вверх» при атаке / уничтожении.</summary>
        public const float DisappearDuration = 1.0f;

        private enum LifePhase
        {
            None,
            Appearing,
            Active,
            Leaving
        }

        private enum FacingMode
        {
            Player,
            DeviceCenter
        }

        [Header("Подвес на нити (появление / исчезновение, по 1.0 с)")]
        [Tooltip("С какой высоты над своим нормальным положением враг опускается при появлении, метры.")]
        [SerializeField, Min(0f)] private float appearHeight = 3f;
        [Tooltip("На какую высоту враг улетает вверх при атаке / уничтожении, метры.")]
        [SerializeField, Min(0f)] private float disappearHeight = 3f;

        [Header("Поворот")]
        [Tooltip("Player — картонка всегда смотрит на игрока (только по горизонтали). DeviceCenter — на Девайс.")]
        [SerializeField] private FacingMode facing = FacingMode.Player;
        [Tooltip("Доворот модели вокруг вертикали, градусы. Модели из Blender смотрят лицом в −Z Unity → 180. " +
                 "Если к игроку повёрнута спина — поставьте 0.")]
        [SerializeField] private float modelYawOffset = 180f;

        [Header("Вспышка по врагу")]
        [Tooltip("Слабая вспышка на враге при каждом попадании вспышки камеры.")]
        [SerializeField] private WeakFlashSettings hitFlash = WeakFlashSettings.Default;

        [Header("SFX №8 / №9 / №10 — Звук врага · LOOP (из префаба)")]
        [Tooltip("AudioSource на дочернем объекте префаба врага. Clip: Normal — SFX №8, Tough — SFX №9, Spiral — SFX №10. " +
                 "Запускается при спавне, прекращается при атаке/уничтожении. Если пусто — берётся первый AudioSource в префабе.")]
        [SerializeField] private AudioSource enemyLoopSource;
        [Tooltip("Начинать звук со случайного места клипа, чтобы несколько врагов не звучали в унисон.")]
        [SerializeField] private bool randomizeLoopStart = true;

        [Header("Анимация модели (покачивание, клип «Animation»)")]
        [Tooltip("Имя состояния в Animator Controller. Пусто — состояние по умолчанию.")]
        [SerializeField] private string swayStateName = "";
        [Tooltip("Начинать покачивание со случайного кадра, чтобы призраки не качались синхронно.")]
        [SerializeField] private bool randomizeAnimationStart = true;
        [Tooltip("Необязательный Bool-параметр «идёт» в Animator.")]
        [SerializeField] private string movingBoolParameter = "IsMoving";
        [Tooltip("Анимация добавляется поверх позы модели из префаба (поворот/масштаб/сдвиг префаба сохраняются). " +
                 "Нужно для клипов из Blender, которые анимируют сам корень модели.")]
        [SerializeField] private bool keepPrefabPoseUnderAnimation = true;

        [Header("Physics")]
        [Tooltip("Слой, назначаемый врагу (для Raycast вспышки). Пусто — не менять.")]
        [SerializeField] private string enemyLayerName = "Enemy";

        private Animator animator;
        private Camera playerCamera;
        private Coroutine lifeRoutine;
        private LifePhase phase = LifePhase.None;
        private float verticalOffset;
        private bool isRemoved;
        private bool removedNotified;
        private bool isInitialized;
        private int movingBoolHash;

        // Поза модели из префаба и поза первого кадра клипа (для наложения анимации поверх префаба).
        private Transform modelTransform;
        private Vector3 restLocalPosition;
        private Quaternion restLocalRotation = Quaternion.identity;
        private Vector3 restLocalScale = Vector3.one;
        private Vector3 clipBasePosition;
        private Quaternion clipBaseRotation = Quaternion.identity;
        private Vector3 clipBaseScale = Vector3.one;
        private bool hasClipBase;
        private Vector3 lastWrittenPosition;
        private Quaternion lastWrittenRotation;
        private Vector3 lastWrittenScale;
        private bool hasLastWritten;

        /// <summary>Враг уничтожен вспышкой — засчитывается фотография.</summary>
        public event Action<EnemyBase> Photographed;

        /// <summary>Враг дошёл до Девайса и атаковал.</summary>
        public event Action<EnemyBase> AttackedDevice;

        /// <summary>Враг выбыл из игры (уничтожен / атаковал / убран). Визуальный улёт может ещё идти.</summary>
        public event Action<EnemyBase> Removed;

        public abstract EnemyType Type { get; }
        protected abstract int MaxHitPoints { get; }

        public int CurrentHitPoints { get; private set; }
        public int SpawnPointIndex { get; private set; }
        public bool IsAlive => isInitialized && !isRemoved && CurrentHitPoints > 0;

        /// <summary>Враг приземлился и участвует в игре.</summary>
        public bool IsLanded => phase == LifePhase.Active;

        /// <summary>Можно навести прицел и сфотографировать: жив и НЕ в анимации появления/исчезновения.</summary>
        public bool IsTargetable => IsAlive && phase == LifePhase.Active;

        protected Transform ArenaRoot { get; private set; }
        protected DeviceHealth Device { get; private set; }
        protected float SpawnAngleDegrees { get; private set; }

        /// <summary>Текущий полярный угол врага вокруг Девайса (градусы, 0 = +Z GameplayRoot).</summary>
        protected float CurrentAngleDegrees { get; private set; }

        /// <summary>Текущее расстояние врага от центра Девайса по полу (м).</summary>
        protected float CurrentRadius { get; private set; }

        /// <summary>Мировая точка центра хитбокса.</summary>
        public Vector3 HitboxCenterWorld => transform.TransformPoint(new Vector3(0f, HitboxHeight * 0.5f / SafeScaleY(), 0f));

        #region Lifecycle

        protected virtual void Awake()
        {
            animator = GetComponentInChildren<Animator>();

            if (animator != null)
            {
                // Движение делает код — анимация не должна сдвигать призрака.
                animator.applyRootMotion = false;
                // Покачивание не останавливается, когда призрак вне кадра AR-камеры
                // (и Animator пишет позу каждый кадр — это нужно для наложения поверх префаба).
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

                if (animator.transform == transform)
                {
                    Debug.LogWarning("[EnemyBase] Animator стоит на корне врага — анимация будет спорить с движением. " +
                                     "Перенесите Animator на дочерний объект модели.", this);
                }
                else
                {
                    // Поза модели ровно такая, как в префабе (до первого кадра анимации).
                    modelTransform = animator.transform;
                    restLocalPosition = modelTransform.localPosition;
                    restLocalRotation = modelTransform.localRotation;
                    restLocalScale = modelTransform.localScale;
                }
            }

            movingBoolHash = string.IsNullOrEmpty(movingBoolParameter) ? 0 : Animator.StringToHash(movingBoolParameter);
        }

        /// <summary>
        /// Вызывается спавнером сразу после Instantiate.
        /// </summary>
        public void Initialize(EnemySpawnContext context)
        {
            if (isInitialized)
            {
                return;
            }

            ArenaRoot = context.ArenaRoot;
            Device = context.Device;
            SpawnPointIndex = context.SpawnPointIndex;
            SpawnAngleDegrees = context.SpawnAngleDegrees;
            CurrentHitPoints = Mathf.Max(1, MaxHitPoints);

            if (ArenaRoot != null && transform.parent != ArenaRoot)
            {
                transform.SetParent(ArenaRoot, false);
            }

            SpawnRadius = context.Field.Radius;
            AttackRadius = ARPlacementManager.DeviceCapsuleRadius * context.Field.Factor;

            // Оси FBX повёрнуты. Масштабируем родителя Animator в плоскости поля.
            // ConfigurePhysics компенсирует масштаб и сохраняет исходный хитбокс.
            transform.localScale = Vector3.Scale(transform.localScale, context.Field.HorizontalScale);
            ApplyEnemyLayer();
            ConfigurePhysics();

            // Старт высоко над точкой спавна — дальше «спуск на нити».
            verticalOffset = appearHeight;
            SetPolarPosition(SpawnAngleDegrees, SpawnRadius);
            UpdateFacing();

            FreezeSway(resetToStart: true);
            StartEnemyLoop();

            isInitialized = true;
            OnInitialized();
            lifeRoutine = StartCoroutine(LifeRoutine());
        }

        private IEnumerator LifeRoutine()
        {
            // 1) Появление: ровно 1.0 с, вспышка не действует, к Девайсу не движется.
            phase = LifePhase.Appearing;
            yield return MoveVertical(appearHeight, 0f, AppearDuration, easeOut: true);

            // 2) Приземлился: покачивание + поведение типа.
            phase = LifePhase.Active;
            StartSway();

            yield return BehaviourRoutine();

            if (!isRemoved)
            {
                PerformAttack();
            }
        }

        /// <summary>
        /// Поведение конкретного типа (начинается ПОСЛЕ приземления). Должно завершиться в точке атаки.
        /// </summary>
        protected abstract IEnumerator BehaviourRoutine();

        /// <summary>Хук после инициализации (визуальные настройки наследников).</summary>
        protected virtual void OnInitialized()
        {
        }

        /// <summary>Хук после получения урона без смерти (например, мигание у Tough).</summary>
        protected virtual void OnDamaged()
        {
        }

        /// <summary>Хук начала улёта вверх (например, Tough прекращает мигание).</summary>
        protected virtual void OnLeaving()
        {
        }

        private void LateUpdate()
        {
            if (!isInitialized)
            {
                return;
            }

            // Animator уже записал позу этого кадра (анимация обновляется до LateUpdate).
            ApplyAnimationOverPrefabPose();
            UpdateFacing();
        }

        protected virtual void OnDestroy()
        {
            NotifyRemoved();
        }

        #endregion

        #region Movement Helpers

        /// <summary>
        /// Движение строго по прямой радиальной линии к центру Девайса с текущим углом.
        /// Интерполяция по времени гарантирует точную длительность (например, 2.5 м за ровно 10.0 с).
        /// </summary>
        protected IEnumerator MoveRadially(float fromRadius, float toRadius, float duration)
        {
            float angle = CurrentAngleDegrees;
            SetMoving(true);

            if (duration <= 0f)
            {
                SetPolarPosition(angle, toRadius);
                SetMoving(false);
                yield break;
            }

            float elapsed = 0f;
            SetPolarPosition(angle, fromRadius);

            while (elapsed < duration)
            {
                yield return null;
                elapsed += Time.deltaTime;
                float t = Mathf.Clamp01(elapsed / duration);
                SetPolarPosition(angle, Mathf.Lerp(fromRadius, toRadius, t));
            }

            SetPolarPosition(angle, toRadius);
            SetMoving(false);
        }

        /// <summary>
        /// Ставит врага в полярных координатах вокруг Девайса (плюс текущий вертикальный сдвиг «нити»).
        /// </summary>
        protected void SetPolarPosition(float angleDegrees, float radius)
        {
            CurrentAngleDegrees = angleDegrees;
            CurrentRadius = radius;
            ApplyPosition();

            if (facing == FacingMode.DeviceCenter)
            {
                transform.localRotation = Quaternion.LookRotation(-DirectionFromAngle(angleDegrees), Vector3.up) *
                                          Quaternion.Euler(0f, modelYawOffset, 0f);
            }
        }

        private void ApplyPosition()
        {
            transform.localPosition = DirectionFromAngle(CurrentAngleDegrees) * CurrentRadius + Vector3.up * verticalOffset;
        }

        /// <summary>
        /// Вертикальный «спуск/подъём на нити» за точное время (масштабируемое — пауза замораживает).
        /// </summary>
        private IEnumerator MoveVertical(float from, float to, float duration, bool easeOut)
        {
            verticalOffset = from;
            ApplyPosition();

            float elapsed = 0f;
            while (elapsed < duration)
            {
                yield return null;
                elapsed += Time.deltaTime;
                float t = Mathf.Clamp01(elapsed / duration);

                // Появление: быстро вниз и мягкая «посадка». Исчезновение: медленный старт и резкий улёт.
                float eased = easeOut ? 1f - Mathf.Pow(1f - t, 3f) : t * t * t;
                verticalOffset = Mathf.Lerp(from, to, eased);
                ApplyPosition();
            }

            verticalOffset = to;
            ApplyPosition();
        }

        /// <summary>
        /// Поворот картонки к игроку только по горизонтали (ось Y мира), без наклона вверх/вниз.
        /// </summary>
        private void UpdateFacing()
        {
            if (facing != FacingMode.Player)
            {
                return;
            }

            if (playerCamera == null)
            {
                playerCamera = Camera.main;
                if (playerCamera == null)
                {
                    return;
                }
            }

            Vector3 toPlayer = playerCamera.transform.position - transform.position;
            toPlayer.y = 0f;

            if (toPlayer.sqrMagnitude > 0.0001f)
            {
                // Лицо модели — к игроку (с учётом того, что Blender-модели смотрят в −Z).
                transform.rotation = Quaternion.LookRotation(toPlayer.normalized, Vector3.up) *
                                     Quaternion.Euler(0f, modelYawOffset, 0f);
            }
        }

        /// <summary>
        /// Единичный вектор в плоскости пола GameplayRoot: 0° = +Z, 90° = +X, 180° = −Z, 270° = −X.
        /// </summary>
        public static Vector3 DirectionFromAngle(float angleDegrees)
        {
            float radians = angleDegrees * Mathf.Deg2Rad;
            return new Vector3(Mathf.Sin(radians), 0f, Mathf.Cos(radians));
        }

        protected void SetMoving(bool moving)
        {
            if (animator != null && movingBoolHash != 0 && HasParameter(movingBoolHash))
            {
                animator.SetBool(movingBoolHash, moving);
            }
        }

        #endregion

        #region Damage / Death / Attack

        /// <summary>
        /// Урон от вспышки. Действует только на приземлившегося врага (не во время спуска/улёта).
        /// Возвращает true, если враг уничтожен (засчитана фотография).
        /// </summary>
        public bool ApplyFlashDamage(int amount = 1)
        {
            if (!IsTargetable || amount <= 0)
            {
                return false;
            }

            CurrentHitPoints = Mathf.Max(0, CurrentHitPoints - amount);

            // Слабая вспышка на враге при каждом попадании.
            hitFlash.Spawn(HitboxCenterWorld);

            if (CurrentHitPoints == 0)
            {
                Die();
                return true;
            }

            OnDamaged();
            return false;
        }

        /// <summary>
        /// Уничтожение вспышкой: звук и покачивание прекращаются, засчитывается фото, враг улетает вверх.
        /// </summary>
        private void Die()
        {
            if (isRemoved)
            {
                return;
            }

            StopLife();
            Photographed?.Invoke(this);
            NotifyRemoved();
            BeginLeave();
        }

        /// <summary>
        /// Атака: враг достиг радиуса атаки. Девайс теряет 1 HP, звук и покачивание прекращаются,
        /// враг улетает вверх (фото не засчитывается).
        /// </summary>
        private void PerformAttack()
        {
            if (isRemoved)
            {
                return;
            }

            StopLife();
            SetMoving(false);

            // Помечаем выбытие ДО атаки: если атака фатальна, спавнер вызовет DespawnAll,
            // и этот враг не должен обрабатываться повторно.
            isRemoved = true;

            if (Device != null)
            {
                Device.ReceiveAttack();
            }

            AttackedDevice?.Invoke(this);
            NotifyRemoved();
            BeginLeave();
        }

        /// <summary>
        /// Принудительное удаление: withEffects — улёт вверх (победа и поражение), иначе мгновенно.
        /// </summary>
        public void Despawn(bool withEffects)
        {
            if (isRemoved)
            {
                return;
            }

            StopLife();
            NotifyRemoved();

            if (withEffects)
            {
                BeginLeave();
            }
            else
            {
                Destroy(gameObject);
            }
        }

        private void BeginLeave()
        {
            if (phase == LifePhase.Leaving)
            {
                return;
            }

            phase = LifePhase.Leaving;
            OnLeaving();
            StartCoroutine(LeaveRoutine());
        }

        private IEnumerator LeaveRoutine()
        {
            yield return MoveVertical(verticalOffset, verticalOffset + disappearHeight, DisappearDuration, easeOut: false);
            Destroy(gameObject);
        }

        private void NotifyRemoved()
        {
            isRemoved = true;

            if (removedNotified)
            {
                return;
            }

            removedNotified = true;
            Removed?.Invoke(this);
        }

        private void StopLife()
        {
            StopEnemyLoop();
            FreezeSway(resetToStart: false);

            if (lifeRoutine != null)
            {
                StopCoroutine(lifeRoutine);
                lifeRoutine = null;
            }
        }

        #endregion

        #region Sway Animation

        /// <summary>
        /// Заморозить покачивание: до приземления — на первом кадре, после атаки/уничтожения — на текущем.
        /// </summary>
        private void FreezeSway(bool resetToStart)
        {
            if (animator == null || animator.runtimeAnimatorController == null)
            {
                return;
            }

            if (resetToStart)
            {
                int hash = ResolveSwayStateHash();
                if (hash != 0)
                {
                    animator.Play(hash, 0, 0f);
                }

                animator.Update(0f);
                CaptureClipBasePose();
            }

            animator.speed = 0f;
        }

        /// <summary>
        /// Запоминает позу первого кадра клипа: дальше в LateUpdate к позе префаба прибавляется только
        /// РАЗНИЦА между текущим кадром и первым (само покачивание).
        /// </summary>
        private void CaptureClipBasePose()
        {
            if (modelTransform == null || !keepPrefabPoseUnderAnimation)
            {
                return;
            }

            clipBasePosition = modelTransform.localPosition;
            clipBaseRotation = modelTransform.localRotation;
            clipBaseScale = modelTransform.localScale;
            hasClipBase = true;
            hasLastWritten = false;

            ApplyAnimationOverPrefabPose();
        }

        /// <summary>
        /// Поза модели = поза из префаба + (текущий кадр клипа − первый кадр клипа).
        /// Клипы из Blender анимируют сам корень модели (позицию, поворот −90°, масштаб) и без этого
        /// стирали бы поворот/масштаб/сдвиг префаба.
        /// </summary>
        private void ApplyAnimationOverPrefabPose()
        {
            if (!keepPrefabPoseUnderAnimation || !hasClipBase || modelTransform == null)
            {
                return;
            }

            Vector3 animatedPosition = modelTransform.localPosition;
            Quaternion animatedRotation = modelTransform.localRotation;
            Vector3 animatedScale = modelTransform.localScale;

            // Если Animator в этом кадре ничего не записал — наши значения уже стоят, повторно не применяем.
            if (hasLastWritten &&
                animatedPosition == lastWrittenPosition &&
                animatedRotation == lastWrittenRotation &&
                animatedScale == lastWrittenScale)
            {
                return;
            }

            Vector3 positionDelta = animatedPosition - clipBasePosition;
            Quaternion rotationDelta = animatedRotation * Quaternion.Inverse(clipBaseRotation);
            Vector3 scaleRatio = new Vector3(
                SafeRatio(animatedScale.x, clipBaseScale.x),
                SafeRatio(animatedScale.y, clipBaseScale.y),
                SafeRatio(animatedScale.z, clipBaseScale.z));

            modelTransform.localPosition = restLocalPosition + positionDelta;
            modelTransform.localRotation = rotationDelta * restLocalRotation;
            modelTransform.localScale = Vector3.Scale(restLocalScale, scaleRatio);

            lastWrittenPosition = modelTransform.localPosition;
            lastWrittenRotation = modelTransform.localRotation;
            lastWrittenScale = modelTransform.localScale;
            hasLastWritten = true;
        }

        private static float SafeRatio(float value, float baseValue)
        {
            return Mathf.Abs(baseValue) > 0.000001f ? value / baseValue : 1f;
        }

        /// <summary>Запуск покачивания в момент приземления.</summary>
        private void StartSway()
        {
            if (animator == null || animator.runtimeAnimatorController == null)
            {
                return;
            }

            animator.speed = 1f;

            int hash = ResolveSwayStateHash();
            float startTime = randomizeAnimationStart ? UnityEngine.Random.value : 0f;

            if (hash != 0)
            {
                animator.Play(hash, 0, startTime);
            }
            else
            {
                animator.Play(animator.GetCurrentAnimatorStateInfo(0).fullPathHash, 0, startTime);
            }
        }

        private int ResolveSwayStateHash()
        {
            if (string.IsNullOrEmpty(swayStateName))
            {
                return 0;
            }

            int hash = Animator.StringToHash(swayStateName);
            if (animator.HasState(0, hash))
            {
                return hash;
            }

            Debug.LogWarning($"[EnemyBase] В Animator нет состояния «{swayStateName}» — используется состояние по умолчанию.", this);
            return 0;
        }

        #endregion

        #region Audio

        /// <summary>
        /// SFX №8/9/10 — зацикленный объёмный звук врага из его префаба. Выход — группа SFX.
        /// </summary>
        private void StartEnemyLoop()
        {
            if (enemyLoopSource == null)
            {
                enemyLoopSource = GetComponentInChildren<AudioSource>(true);
            }

            if (enemyLoopSource == null || enemyLoopSource.clip == null)
            {
                return;
            }

            enemyLoopSource.playOnAwake = false;
            enemyLoopSource.loop = true;
            enemyLoopSource.dopplerLevel = 0f;

            if (enemyLoopSource.outputAudioMixerGroup == null && GameAudio.Instance != null)
            {
                enemyLoopSource.outputAudioMixerGroup = GameAudio.Instance.SfxGroup;
            }

            if (randomizeLoopStart)
            {
                enemyLoopSource.time = UnityEngine.Random.Range(0f, Mathf.Max(0f, enemyLoopSource.clip.length - 0.05f));
            }

            enemyLoopSource.Play();
        }

        private void StopEnemyLoop()
        {
            if (enemyLoopSource != null)
            {
                enemyLoopSource.Stop();
            }
        }

        #endregion

        #region Setup

        /// <summary>
        /// CapsuleCollider 2.0 × 1.0 м (ось Y, основание в pivot) + кинематический Rigidbody,
        /// чтобы движущийся коллайдер корректно обновлялся в физике.
        /// </summary>
        private void ConfigurePhysics()
        {
            CapsuleCollider capsule = GetComponent<CapsuleCollider>();
            if (capsule == null)
            {
                capsule = gameObject.AddComponent<CapsuleCollider>();
            }

            Vector3 scale = transform.lossyScale;
            float horizontalScale = Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.z), 0.0001f);
            float verticalScale = SafeScaleY();

            capsule.direction = 1;
            capsule.radius = HitboxRadius / horizontalScale;
            capsule.height = HitboxHeight / verticalScale;
            capsule.center = new Vector3(0f, HitboxHeight * 0.5f / verticalScale, 0f);
            capsule.isTrigger = false;

            Rigidbody body = GetComponent<Rigidbody>();
            if (body == null)
            {
                body = gameObject.AddComponent<Rigidbody>();
            }

            body.isKinematic = true;
            body.useGravity = false;
            body.interpolation = RigidbodyInterpolation.None;
        }

        private void ApplyEnemyLayer()
        {
            if (string.IsNullOrEmpty(enemyLayerName))
            {
                return;
            }

            int layer = LayerMask.NameToLayer(enemyLayerName);
            if (layer < 0)
            {
                Debug.LogWarning($"[EnemyBase] Слой '{enemyLayerName}' не существует. Добавьте его в Tags & Layers.", this);
                return;
            }

            SetLayerRecursively(transform, layer);
        }

        private static void SetLayerRecursively(Transform root, int layer)
        {
            root.gameObject.layer = layer;
            for (int i = 0; i < root.childCount; i++)
            {
                SetLayerRecursively(root.GetChild(i), layer);
            }
        }

        private float SafeScaleY()
        {
            return Mathf.Max(Mathf.Abs(transform.lossyScale.y), 0.0001f);
        }

        private bool HasParameter(int hash)
        {
            if (animator == null || animator.runtimeAnimatorController == null)
            {
                return false;
            }

            AnimatorControllerParameter[] parameters = animator.parameters;
            for (int i = 0; i < parameters.Length; i++)
            {
                if (parameters[i].nameHash == hash)
                {
                    return true;
                }
            }

            return false;
        }

        #endregion
    }
}
