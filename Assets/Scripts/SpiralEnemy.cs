using System.Collections;
using AetherOutpost.Core;
using UnityEngine;

namespace AetherOutpost.Gameplay
{
    /// <summary>
    /// Type C — Spiral (Module 4.3, скорость изменена по решению заказчика):
    /// HP = 1 (одна вспышка).
    /// Фаза 0: «спуск на нити» 1.0 с (EnemyBase). Фаза 1: после приземления кружит по краю поля.
    ///   Направление — 50% по часовой, 50% против. Один полный круг (360°) — ровно 5.0 с.
    ///   Ровно 2 круга (10.0 с), остановка точно в исходной точке спавна.
    /// Фаза 2: рывок по прямой к Девайсу ровно за 2.0 с, затем атака.
    /// Итого от приземления до атаки ровно 12.0 с (от спавна — 13.0 с с учётом спуска).
    ///
    /// Математика орбиты (угол в плоскости пола GameplayRoot, 0° = +Z, рост угла = по часовой при виде сверху):
    ///   θ(t) = θ₀ + dir · 360° · t / T,  t ∈ [0; 10],  T = 5 с,  dir ∈ {+1, −1}
    ///   позиция = (sin θ, 0, cos θ) · SpawnRadius;  θ(10) = θ₀ ± 720° ≡ θ₀ — точка спавна.
    /// </summary>
    public sealed class SpiralEnemy : EnemyBase
    {
        public const int HitPoints = 1;
        public const float RevolutionDuration = 5.0f;
        public const int RevolutionCount = 2;
        public const float OrbitDuration = RevolutionDuration * RevolutionCount;
        public const float DashDuration = 2.0f;

        /// <summary>Время от приземления до атаки: 10.0 + 2.0 = 12.0 с (плюс 1.0 с спуска при появлении).</summary>
        public const float TotalTimeToAttack = OrbitDuration + DashDuration;

        /// <summary>Угловая скорость орбиты: 360° / 5 с = 72 °/с.</summary>
        public const float AngularSpeedDegrees = 360f / RevolutionDuration;

        /// <summary>+1 — по часовой стрелке (вид сверху), −1 — против.</summary>
        public int OrbitDirection { get; private set; } = 1;

        public bool IsClockwise => OrbitDirection > 0;
        public bool IsDashing { get; private set; }

        public override EnemyType Type => EnemyType.Spiral;
        protected override int MaxHitPoints => HitPoints;

        protected override void OnInitialized()
        {
            // Ровно 50 / 50.
            OrbitDirection = Random.Range(0, 2) == 0 ? 1 : -1;
        }

        protected override IEnumerator BehaviourRoutine()
        {
            float startAngle = SpawnAngleDegrees;
            float elapsed = 0f;

            // --- Фаза 1: 2 полных круга по периметру за 10.0 с (OrbitDuration) ---
            SetMoving(true);
            SetPolarPosition(startAngle, SpawnRadius);

            while (elapsed < OrbitDuration)
            {
                yield return null;
                elapsed = Mathf.Min(elapsed + Time.deltaTime, OrbitDuration);

                float angle = startAngle + OrbitDirection * AngularSpeedDegrees * elapsed;
                SetPolarPosition(Mathf.Repeat(angle, 360f), SpawnRadius);
            }

            // Точная остановка в исходной точке спавна (компенсация погрешности float).
            SetPolarPosition(startAngle, SpawnRadius);

            // --- Фаза 2: рывок за 2.0 с (DashDuration) прямо к Девайсу ---
            IsDashing = true;
            yield return MoveRadially(SpawnRadius, AttackRadius, DashDuration);
        }
    }
}
