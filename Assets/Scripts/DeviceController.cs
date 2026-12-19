using System.Collections;
using AetherOutpost.Core;
using UnityEngine;

namespace AetherOutpost.Gameplay
{
    /// <summary>
    /// Управление моделью Девайса (Device_Model из FBX):
    /// • выравнивание: низ модели ставится точно на пол, центр — точно в точку установки (центр поля 3 м);
    /// • анимация «Activate» растягивается ровно на время установки (5.0 с), даже если клип короче;
    /// • по окончании — плавный переход в зацикленный «Idle» (вращение радара) с нормальной скоростью;
    /// • звуки Девайса идут ИЗ ПРЕФАБА (дочерние объекты с AudioSource, объёмный 3D-звук):
    ///     SFX №2 — установка (первые 5 с), SFX №3 — активация (после установки),
    ///     SFX №4 — звук поля, loop, одновременно с №3 и до уничтожения поля;
    /// • Freeze() — мгновенная остановка анимации и звука поля (поражение).
    /// Вешается на корень префаба Device (родитель Device_Model). Если не повешен — добавляется автоматически.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class DeviceController : MonoBehaviour
    {
        [Header("Animator")]
        [Tooltip("Animator на Device_Model. Если пусто — ищется среди дочерних.")]
        [SerializeField] private Animator animator;
        [Tooltip("Имя состояния активации в Device_AC.")]
        [SerializeField] private string activateStateName = "Activate";
        [Tooltip("Имя зацикленного состояния в Device_AC.")]
        [SerializeField] private string idleStateName = "Idle";
        [Tooltip("Длительность плавного перехода Activate → Idle, секунды.")]
        [SerializeField, Range(0f, 1f)] private float idleCrossFadeDuration = 0.25f;
        [Tooltip("Растянуть/сжать клип Activate так, чтобы он длился ровно время установки.")]
        [SerializeField] private bool fitActivateToInstallDuration = true;

        [Header("SFX №2 — Установка Девайса (первые 5 с)")]
        [Tooltip("AudioSource на дочернем объекте префаба. Clip = SFX №2, Loop выкл, Play On Awake выкл.")]
        [SerializeField] private AudioSource sfx02InstallSource;

        [Header("SFX №3 — Активация Девайса (после установки)")]
        [Tooltip("AudioSource на дочернем объекте префаба. Clip = SFX №3, Loop выкл, Play On Awake выкл.")]
        [SerializeField] private AudioSource sfx03ActivationSource;

        [Header("SFX №4 — Звук поля · LOOP (до уничтожения поля)")]
        [Tooltip("AudioSource на дочернем объекте префаба. Clip = SFX №4, Loop ВКЛ (код включит сам), Play On Awake выкл.")]
        [SerializeField] private AudioSource sfx04FieldLoopSource;

        [Tooltip("Плавное затухание SFX №2 в конце установки, секунды.")]
        [SerializeField, Range(0f, 1f)] private float installSoundFadeOut = 0.15f;
        [Tooltip("Плавное появление SFX №4, секунды.")]
        [SerializeField, Range(0f, 3f)] private float fieldLoopFadeIn = 0.5f;

        [Header("Placement Alignment")]
        [Tooltip("Поставить нижнюю точку модели ровно на пол.")]
        [SerializeField] private bool snapBottomToFloor = true;
        [Tooltip("Совместить центр модели (по X/Z) с точкой установки.")]
        [SerializeField] private bool centerHorizontally = true;
        [Tooltip("Ручная доводка поворота модели (градусы), если FBX повёрнут. Обычно (0, 0, 0).")]
        [SerializeField] private Vector3 modelRotationOffset = Vector3.zero;
        [Tooltip("Ручная доводка смещения (метры) после автоматического выравнивания.")]
        [SerializeField] private Vector3 modelPositionOffset = Vector3.zero;

        private int activateStateHash;
        private int idleStateHash;
        private bool isFrozen;
        private Coroutine installFadeRoutine;
        private Coroutine fieldFadeRoutine;
        private float fieldLoopTargetVolume = 1f;

        public Animator Animator => animator;
        public bool HasAnimator => animator != null && animator.runtimeAnimatorController != null;
        public bool IsFrozen => isFrozen;
        public bool IsIdle { get; private set; }

        private void Awake()
        {
            if (animator == null)
            {
                animator = GetComponentInChildren<Animator>(true);
            }

            activateStateHash = Animator.StringToHash(activateStateName);
            idleStateHash = Animator.StringToHash(idleStateName);

            if (animator != null)
            {
                // Корень игрового поля двигает только код; анимация не должна сдвигать модель.
                animator.applyRootMotion = false;
                // Иначе анимация встанет, когда Девайс выйдет из кадра AR-камеры.
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                // Пауза игры (timeScale = 0) замораживает и анимацию.
                animator.updateMode = AnimatorUpdateMode.Normal;
            }

            PrepareSource(sfx02InstallSource, loop: false);
            PrepareSource(sfx03ActivationSource, loop: false);
            PrepareSource(sfx04FieldLoopSource, loop: true);

            if (sfx04FieldLoopSource != null)
            {
                fieldLoopTargetVolume = sfx04FieldLoopSource.volume;
            }
        }

        #region Alignment

        /// <summary>
        /// Ставит модель в первую позу Activate и выравнивает: низ — на пол, центр — в точку установки.
        /// Вызывается сразу после Instantiate, когда корень префаба уже стоит в (0,0,0) GameplayRoot.
        /// </summary>
        public void PrepareAndAlign()
        {
            transform.localRotation = Quaternion.Euler(modelRotationOffset);
            transform.localPosition = Vector3.zero;

            if (HasAnimator)
            {
                if (animator.HasState(0, activateStateHash))
                {
                    animator.Play(activateStateHash, 0, 0f);
                }

                animator.speed = 0f;
                // Мгновенно применяем первый кадр, чтобы габариты считались по реальной позе.
                animator.Update(0f);
            }

            if (!TryGetBoundsInParentSpace(out Bounds bounds))
            {
                transform.localPosition = modelPositionOffset;
                return;
            }

            Vector3 correction = Vector3.zero;
            if (centerHorizontally)
            {
                correction.x = -bounds.center.x;
                correction.z = -bounds.center.z;
            }

            if (snapBottomToFloor)
            {
                correction.y = -bounds.min.y;
            }

            transform.localPosition = correction + modelPositionOffset;

            Debug.Log($"[DeviceController] Выравнивание модели: смещение {correction.x:F3}, {correction.y:F3}, {correction.z:F3} м; " +
                      $"габариты {bounds.size.x:F2} × {bounds.size.y:F2} × {bounds.size.z:F2} м.", this);
        }

        /// <summary>
        /// Габариты всех рендереров модели в пространстве родителя (GameplayRoot).
        /// </summary>
        private bool TryGetBoundsInParentSpace(out Bounds bounds)
        {
            bounds = default;
            Renderer[] renderers = GetComponentsInChildren<Renderer>(true);
            Transform space = transform.parent != null ? transform.parent : transform;
            bool hasBounds = false;

            for (int r = 0; r < renderers.Length; r++)
            {
                Renderer target = renderers[r];
                if (target == null || target is ParticleSystemRenderer || target is TrailRenderer || target is LineRenderer)
                {
                    continue;
                }

                Bounds world = target.bounds;
                Vector3 min = world.min;
                Vector3 max = world.max;

                for (int i = 0; i < 8; i++)
                {
                    var corner = new Vector3(
                        (i & 1) == 0 ? min.x : max.x,
                        (i & 2) == 0 ? min.y : max.y,
                        (i & 4) == 0 ? min.z : max.z);

                    Vector3 local = space.InverseTransformPoint(corner);

                    if (!hasBounds)
                    {
                        bounds = new Bounds(local, Vector3.zero);
                        hasBounds = true;
                    }
                    else
                    {
                        bounds.Encapsulate(local);
                    }
                }
            }

            return hasBounds;
        }

        #endregion

        #region Animation

        /// <summary>
        /// Проигрывает Activate ровно installDuration секунд (замедляя клип, если он короче),
        /// затем переходит в зацикленный Idle с нормальной скоростью.
        /// </summary>
        public IEnumerator PlayActivation(float installDuration)
        {
            if (!HasAnimator)
            {
                yield return new WaitForSeconds(installDuration);
                yield break;
            }

            isFrozen = false;
            IsIdle = false;
            animator.speed = 1f;

            if (animator.HasState(0, activateStateHash))
            {
                animator.Play(activateStateHash, 0, 0f);
            }
            else
            {
                Debug.LogWarning($"[DeviceController] В контроллере нет состояния «{activateStateName}» — играет состояние по умолчанию.", this);
            }

            animator.Update(0f);
            AnimatorStateInfo state = animator.GetCurrentAnimatorStateInfo(0);

            if (fitActivateToInstallDuration && state.length > 0.01f)
            {
                // Клип короче 5 с → speed < 1 (замедление), длиннее → speed > 1.
                animator.speed = state.length / installDuration;
                Debug.Log($"[DeviceController] Клип «{activateStateName}» {state.length:F2} с → speed {animator.speed:F3} " +
                          $"(ровно {installDuration:F1} с).", this);
            }

            float elapsed = 0f;
            while (elapsed < installDuration)
            {
                yield return null;
                elapsed += Time.deltaTime;

                if (isFrozen)
                {
                    yield break;
                }
            }

            EnterIdle();
        }

        /// <summary>
        /// Девайс собран: зацикленное вращение радара с нормальной скоростью.
        /// </summary>
        public void EnterIdle()
        {
            if (isFrozen)
            {
                return;
            }

            IsIdle = true;

            if (!HasAnimator)
            {
                return;
            }

            animator.speed = 1f;

            if (animator.HasState(0, idleStateHash))
            {
                animator.CrossFadeInFixedTime(idleStateHash, idleCrossFadeDuration, 0);
            }
            else
            {
                Debug.LogWarning($"[DeviceController] В контроллере нет состояния «{idleStateName}».", this);
            }
        }

        /// <summary>
        /// Поражение: анимация останавливается мгновенно на текущем кадре.
        /// </summary>
        public void Freeze()
        {
            isFrozen = true;

            if (animator != null)
            {
                animator.speed = 0f;
            }

            // Поле уничтожено — его звук (SFX №4) прекращается мгновенно.
            StopSource(sfx04FieldLoopSource, ref fieldFadeRoutine);
            StopSource(sfx02InstallSource, ref installFadeRoutine);
        }

        #endregion

        #region Device SFX (№2, №3, №4)

        /// <summary>Начало установки: SFX №2 (первые 5 с).</summary>
        public void PlayInstallSound()
        {
            if (sfx02InstallSource == null || sfx02InstallSource.clip == null)
            {
                return;
            }

            StopFade(ref installFadeRoutine);
            sfx02InstallSource.Stop();
            sfx02InstallSource.time = 0f;
            sfx02InstallSource.Play();
        }

        /// <summary>
        /// Установка завершена (поле появляется): SFX №2 затихает, звучит SFX №3 и запускается loop поля SFX №4.
        /// </summary>
        public void OnInstallationComplete()
        {
            if (isFrozen)
            {
                return;
            }

            if (sfx02InstallSource != null && sfx02InstallSource.isPlaying)
            {
                StopFade(ref installFadeRoutine);
                installFadeRoutine = StartCoroutine(FadeSource(sfx02InstallSource, 0f, installSoundFadeOut, true));
            }

            if (sfx03ActivationSource != null && sfx03ActivationSource.clip != null)
            {
                sfx03ActivationSource.Stop();
                sfx03ActivationSource.Play();
            }

            if (sfx04FieldLoopSource != null && sfx04FieldLoopSource.clip != null)
            {
                StopFade(ref fieldFadeRoutine);
                sfx04FieldLoopSource.loop = true;
                sfx04FieldLoopSource.volume = fieldLoopFadeIn > 0f ? 0f : fieldLoopTargetVolume;
                sfx04FieldLoopSource.Play();

                if (fieldLoopFadeIn > 0f)
                {
                    fieldFadeRoutine = StartCoroutine(FadeSource(sfx04FieldLoopSource, fieldLoopTargetVolume, fieldLoopFadeIn, false));
                }
            }
        }

        private static void PrepareSource(AudioSource source, bool loop)
        {
            if (source == null)
            {
                return;
            }

            source.playOnAwake = false;
            source.loop = loop;
            source.Stop();

            if (source.outputAudioMixerGroup == null && GameAudio.Instance != null)
            {
                source.outputAudioMixerGroup = GameAudio.Instance.SfxGroup;
            }
        }

        private void StopSource(AudioSource source, ref Coroutine routine)
        {
            StopFade(ref routine);

            if (source != null)
            {
                source.Stop();
            }
        }

        private void StopFade(ref Coroutine routine)
        {
            if (routine != null)
            {
                StopCoroutine(routine);
                routine = null;
            }
        }

        private static IEnumerator FadeSource(AudioSource source, float target, float duration, bool stopAtEnd)
        {
            float start = source.volume;
            float elapsed = 0f;

            while (elapsed < duration && source != null)
            {
                yield return null;
                elapsed += Time.deltaTime;
                source.volume = Mathf.Lerp(start, target, Mathf.Clamp01(elapsed / duration));
            }

            if (source == null)
            {
                yield break;
            }

            source.volume = target;
            if (stopAtEnd)
            {
                source.Stop();
                source.volume = start;
            }
        }

        #endregion
    }
}
