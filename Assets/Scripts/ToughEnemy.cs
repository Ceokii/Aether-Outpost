using System.Collections;
using AetherOutpost.Core;
using UnityEngine;

namespace AetherOutpost.Gameplay
{
    /// <summary>
    /// Type B — Tough (Module 4.3):
    /// HP = 2 (две вспышки), после приземления (1.0 с) идёт по прямой к Девайсу ровно 15.0 с.
    /// После первой вспышки МЕНЯЕТСЯ ВЫРАЖЕНИЕ ЛИЦА (вместо мигания) и враг продолжает движение без остановки.
    ///
    /// Смена лица (оптимально для телефонов — без дополнительных объектов и анимаций):
    ///  • Способ A (рекомендуемый): подмена меша у того же MeshRenderer — Damaged Mesh (+ при необходимости материалы).
    ///    Один рендерер, один Animator, покачивание не сбивается.
    ///  • Способ B: переключение объектов — Hide When Damaged / Show When Damaged (например, две готовые модели).
    /// Можно использовать оба одновременно.
    /// </summary>
    public sealed class ToughEnemy : EnemyBase
    {
        public const int HitPoints = 2;
        public const float ApproachDuration = 15.0f;

        /// <summary>Скорость на данном поле, м/с.</summary>
        public float Speed => ApproachDistance / ApproachDuration;

        [Header("Смена выражения лица после 1-й вспышки — способ A (подмена меша)")]
        [Tooltip("MeshFilter модели с лицом (обычно объект Body внутри модели).")]
        [SerializeField] private MeshFilter expressionMeshFilter;
        [Tooltip("Меш «повреждённого» лица — объект Body из второго FBX (раскройте FBX в Project и перетащите меш).")]
        [SerializeField] private Mesh damagedMesh;
        [Tooltip("Необязательно: материалы для повреждённого меша (если порядок/набор материалов отличается). Пусто — прежние.")]
        [SerializeField] private Material[] damagedMaterials = new Material[0];

        [Header("Смена выражения лица — способ B (переключение объектов)")]
        [Tooltip("Объекты, которые скрываются после 1-й вспышки (например, модель с обычным лицом).")]
        [SerializeField] private GameObject[] hideWhenDamaged = new GameObject[0];
        [Tooltip("Объекты, которые показываются после 1-й вспышки (например, модель с испуганным лицом). В префабе — выключены.")]
        [SerializeField] private GameObject[] showWhenDamaged = new GameObject[0];

        [Header("Акцент смены лица")]
        [Tooltip("Короткий «толчок» масштаба модели в момент смены лица (0 — без него).")]
        [SerializeField, Range(0f, 0.5f)] private float punchScale = 0.15f;
        [SerializeField, Range(0.05f, 1f)] private float punchDuration = 0.25f;

        private MeshRenderer expressionRenderer;
        private Transform punchTarget;
        private Vector3 punchBaseScale = Vector3.one;
        private bool isDamagedLook;

        public override EnemyType Type => EnemyType.Tough;
        protected override int MaxHitPoints => HitPoints;
        public bool IsDamagedLook => isDamagedLook;

        // Для прогрева на экране загрузки (PrefabWarmup): меш и материалы «повреждённого» лица.
        public Mesh DamagedMeshForWarmup => damagedMesh;
        public Transform ExpressionTransformForWarmup => expressionMeshFilter != null ? expressionMeshFilter.transform : null;
        public Material[] DamagedMaterialsForWarmup
        {
            get
            {
                if (damagedMaterials != null && damagedMaterials.Length > 0)
                {
                    return damagedMaterials;
                }

                MeshRenderer meshRenderer = expressionMeshFilter != null ? expressionMeshFilter.GetComponent<MeshRenderer>() : null;
                return meshRenderer != null ? meshRenderer.sharedMaterials : null;
            }
        }

        protected override void Awake()
        {
            base.Awake();

            expressionMeshFilter = ResolveExpressionMeshFilter();

            if (expressionMeshFilter != null)
            {
                expressionRenderer = expressionMeshFilter.GetComponent<MeshRenderer>();
                punchTarget = expressionMeshFilter.transform;
                punchBaseScale = punchTarget.localScale;
            }

            // Объекты «повреждённого» вида гарантированно скрыты до первой вспышки.
            SetActiveAll(showWhenDamaged, false);
        }

        protected override IEnumerator BehaviourRoutine()
        {
            yield return MoveRadially(SpawnRadius, AttackRadius, ApproachDuration);
        }

        /// <summary>
        /// Первая вспышка: HP 2 → 1. Меняем выражение лица, движение не прерывается.
        /// </summary>
        protected override void OnDamaged()
        {
            if (isDamagedLook)
            {
                return;
            }

            isDamagedLook = true;

            // Способ A: подмена меша на том же рендерере.
            if (expressionMeshFilter != null && damagedMesh != null)
            {
                expressionMeshFilter.sharedMesh = damagedMesh;

                if (expressionRenderer != null && damagedMaterials != null && damagedMaterials.Length > 0)
                {
                    expressionRenderer.sharedMaterials = damagedMaterials;
                }
            }

            // Способ B: переключение объектов.
            SetActiveAll(hideWhenDamaged, false);
            SetActiveAll(showWhenDamaged, true);

            if ((expressionMeshFilter == null || damagedMesh == null) && hideWhenDamaged.Length == 0 && showWhenDamaged.Length == 0)
            {
                Debug.LogWarning("[ToughEnemy] Смена лица не настроена: назначьте Damaged Mesh или объекты Hide/Show When Damaged.", this);
            }

            if (punchScale > 0f && punchTarget != null)
            {
                StartCoroutine(PunchRoutine());
            }
        }

        /// <summary>
        /// Короткий «толчок» масштаба: 1 → 1+punch → 1 (масштабируемое время, пауза замораживает).
        /// </summary>
        private IEnumerator PunchRoutine()
        {
            float elapsed = 0f;
            while (elapsed < punchDuration)
            {
                yield return null;
                elapsed += Time.deltaTime;
                float t = Mathf.Clamp01(elapsed / punchDuration);
                float bump = Mathf.Sin(t * Mathf.PI) * punchScale;
                punchTarget.localScale = punchBaseScale * (1f + bump);
            }

            punchTarget.localScale = punchBaseScale;
        }

        /// <summary>
        /// Возвращает MeshFilter ИМЕННО этого врага.
        /// Если в поле перетащен MeshFilter из FBX в окне Project (а не из иерархии префаба) или поле пустое,
        /// ищем среди потомков объект с тем же именем (например, «Body»), иначе — с мешем того же имени,
        /// что и Damaged Mesh. Без этого меш менялся бы у ассета модели, а не у врага на сцене.
        /// </summary>
        private MeshFilter ResolveExpressionMeshFilter()
        {
            MeshFilter assigned = expressionMeshFilter;
            if (assigned != null && assigned.transform.IsChildOf(transform))
            {
                return assigned;
            }

            MeshFilter[] filters = GetComponentsInChildren<MeshFilter>(true);
            MeshFilter found = null;

            if (assigned != null)
            {
                string wantedName = assigned.gameObject.name;
                for (int i = 0; i < filters.Length && found == null; i++)
                {
                    if (filters[i].gameObject.name == wantedName)
                    {
                        found = filters[i];
                    }
                }
            }

            if (found == null && damagedMesh != null)
            {
                for (int i = 0; i < filters.Length && found == null; i++)
                {
                    Mesh mesh = filters[i].sharedMesh;
                    if (mesh != null && mesh != damagedMesh && mesh.name == damagedMesh.name)
                    {
                        found = filters[i];
                    }
                }
            }

            if (found != null)
            {
                if (assigned != null)
                {
                    Debug.LogWarning($"[ToughEnemy] Expression Mesh Filter указывает на объект вне врага (вероятно, Body из FBX в Project). " +
                                     $"Использую «{found.gameObject.name}» внутри префаба. Перетащите в поле Body из иерархии префаба.", this);
                }

                return found;
            }

            if (assigned != null || damagedMesh != null)
            {
                Debug.LogWarning("[ToughEnemy] Не найден MeshFilter лица внутри врага — выражение лица не сменится. " +
                                 "Перетащите в Expression Mesh Filter объект Body из иерархии префаба.", this);
            }

            return null;
        }

        private static void SetActiveAll(GameObject[] objects, bool active)
        {
            if (objects == null)
            {
                return;
            }

            for (int i = 0; i < objects.Length; i++)
            {
                if (objects[i] != null && objects[i].activeSelf != active)
                {
                    objects[i].SetActive(active);
                }
            }
        }
    }
}
